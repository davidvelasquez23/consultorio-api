// Servidor MCP propio para PostgreSQL. Único camino a la base.
// Base clinica_kw1m con DATABASE_URL o, con el argumento --pruebas, la base de pruebas con DATABASE_URL_PRUEBAS
// (mcp/destino.mjs). Las toma del .env del backend o del entorno del proceso que lanza el MCP.
// Nunca escribe la URL ni sus partes en la salida.
//
// Herramientas:
//   query              Lectura y escritura. Pasa por el candado (mcp/candado.mjs).
//   aplicar_migracion  Ejecuta un archivo de db/migrations/ ya confirmado en Git, todo o nada,
//                      y lo registra en public.schema_migrations en la misma transacción.
//   ejecutar_script    Ejecuta un archivo de db/scripts/ ya confirmado en Git, todo o nada.
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { fileURLToPath } from "node:url";
import path from "node:path";
import pg from "pg";
import { z } from "zod";
import { revisarSql, tieneControlDeTransaccion } from "./candado.mjs";
import { destino, motivoDeRechazo } from "./destino.mjs";

// timestamp (sin zona) y date se devuelven como texto, tal cual los da PostgreSQL.
// Si no, pg los interpreta con la zona de Windows y los muestra corridos (hora de Honduras con "Z").
pg.types.setTypeParser(pg.types.builtins.TIMESTAMP, (v) => v);
pg.types.setTypeParser(pg.types.builtins.DATE, (v) => v);

const RAIZ = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const MAX_FILAS = 500;

// ---------- Conexión ----------
const DESTINO = destino(process.argv.slice(2));
if (!process.env[DESTINO.variable]) {
  try {
    process.loadEnvFile(path.join(RAIZ, ".env"));
  } catch (err) {
    if (err.code !== "ENOENT") throw err;
  }
}
const URL_BASE = process.env[DESTINO.variable] ?? "";
const RECHAZO = motivoDeRechazo(URL_BASE, DESTINO);
if (RECHAZO && !DESTINO.pruebas) {
  console.error(RECHAZO);
  process.exit(1);
}
// El de pruebas arranca aunque falte su URL (la base puede no existir todavía): cada herramienta responde el motivo.
function verificarDestino() {
  if (RECHAZO) throw new Error(RECHAZO);
}

const pool = new pg.Pool({
  connectionString: RECHAZO ? undefined : URL_BASE,
  max: 2,
  idleTimeoutMillis: 30_000,
  application_name: DESTINO.pruebas ? "mcp-consultorio-pruebas" : "mcp-consultorio",
});
pool.on("error", () => {}); // un cliente inactivo que se cae no debe tumbar el servidor

// Partes de la URL que nunca deben aparecer en un mensaje
const SECRETOS = (() => {
  try {
    const u = new URL(URL_BASE);
    return [URL_BASE, u.password, decodeURIComponent(u.password), u.username, u.hostname].filter(
      (s) => s && s.length >= 4,
    );
  } catch {
    return [URL_BASE];
  }
})();

function ocultar(texto) {
  let t = String(texto ?? "");
  for (const s of SECRETOS) t = t.split(s).join("<oculto>");
  return t;
}

// ---------- Respuestas ----------
const ok = (datos) => ({
  content: [{ type: "text", text: ocultar(JSON.stringify(datos, null, 2)) }],
});

function fallo(err) {
  const datos =
    err instanceof Error && "code" in err && typeof err.code === "string" && err.severity
      ? {
          error: err.message,
          sqlstate: err.code,
          detalle: err.detail,
          sugerencia: err.hint,
          donde: err.where,
          posicion: err.position,
        }
      : { error: err instanceof Error ? err.message : String(err) };
  for (const k of Object.keys(datos)) if (datos[k] === undefined) delete datos[k];
  return { isError: true, content: [{ type: "text", text: ocultar(JSON.stringify(datos, null, 2)) }] };
}

function resumir(resultado) {
  const filas = resultado.rows ?? [];
  const r = { comando: resultado.command, filasAfectadas: resultado.rowCount };
  if (resultado.fields?.length) {
    r.filas = filas.slice(0, MAX_FILAS);
    if (filas.length > MAX_FILAS) r.aviso = `Se muestran ${MAX_FILAS} de ${filas.length} filas.`;
  }
  return r;
}

function verificarCandado(sql) {
  const motivos = revisarSql(sql);
  if (motivos.length) {
    throw new Error(
      `Sentencia bloqueada por el candado: ${motivos.join(", ")}. ` +
        "Solo se ejecuta con el comentario /* autorizado */, que se agrega únicamente con autorización explícita del usuario.",
    );
  }
}

// ---------- Archivos confirmados en Git ----------
function git(...args) {
  return execFileSync("git", ["-C", RAIZ, ...args], {
    maxBuffer: 64 * 1024 * 1024,
    stdio: ["ignore", "pipe", "ignore"],
  });
}

/** Devuelve el contenido del archivo tal como está en HEAD; exige que no tenga cambios sin commit. */
function leerArchivoConfirmado(rutaRelativa) {
  try {
    git("cat-file", "-e", `HEAD:${rutaRelativa}`);
  } catch {
    throw new Error(`${rutaRelativa} no está confirmado en Git. Primero se hace commit.`);
  }
  const pendiente = git("status", "--porcelain", "--", rutaRelativa).toString().trim();
  if (pendiente) throw new Error(`${rutaRelativa} tiene cambios sin commit. Primero se hace commit.`);
  return git("show", `HEAD:${rutaRelativa}`);
}

async function ejecutarEnTransaccion(cuerpo) {
  const cliente = await pool.connect();
  try {
    await cliente.query("BEGIN");
    const resultado = await cuerpo(cliente);
    await cliente.query("COMMIT");
    return resultado;
  } catch (err) {
    await cliente.query("ROLLBACK").catch(() => {});
    throw err;
  } finally {
    cliente.release();
  }
}

// ---------- Servidor ----------
const server = new McpServer({ name: DESTINO.servidor, version: "1.0.0" });

server.registerTool(
  "query",
  {
    description:
      `Ejecuta SQL en la base ${DESTINO.base} (lectura y escritura). Varias sentencias sin parámetros ` +
      "corren en una sola transacción implícita. Bloquea DROP, TRUNCATE, ALTER ... DROP y DELETE/UPDATE " +
      "sin WHERE salvo que lleven /* autorizado */ (solo con autorización explícita del usuario). " +
      `Devuelve como máximo ${MAX_FILAS} filas por resultado.`,
    inputSchema: {
      sql: z.string().min(1).describe("Sentencia(s) SQL"),
      params: z
        .array(z.union([z.string(), z.number(), z.boolean(), z.null()]))
        .optional()
        .describe("Parámetros $1, $2… (solo con una sentencia)"),
    },
    annotations: { destructiveHint: true, openWorldHint: false },
  },
  async ({ sql, params }) => {
    try {
      verificarDestino();
      verificarCandado(sql);
      const resultado = await pool.query(sql, params);
      return ok(Array.isArray(resultado) ? resultado.map(resumir) : resumir(resultado));
    } catch (err) {
      return fallo(err);
    }
  },
);

server.registerTool(
  "aplicar_migracion",
  {
    description:
      `Base ${DESTINO.base}. ` +
      "Aplica un archivo de db/migrations/ (por ejemplo V001__control_y_esquemas.sql) tal como está " +
      "confirmado en Git, en una sola transacción (todo o nada), y lo registra en public.schema_migrations " +
      "(version, nombre, checksum SHA-256, fecha) en la misma transacción. Rechaza versiones ya aplicadas, " +
      "saltos de versión, archivos sin commit y archivos con BEGIN/COMMIT propios. Pasa por el candado.",
    inputSchema: {
      archivo: z.string().regex(/^V\d{3}__[a-z0-9_]+\.sql$/, "Formato esperado: V001__descripcion.sql"),
    },
    annotations: { destructiveHint: true, openWorldHint: false },
  },
  async ({ archivo }) => {
    try {
      verificarDestino();
      const version = Number(archivo.slice(1, 4));
      const bytes = leerArchivoConfirmado(`db/migrations/${archivo}`);
      const sql = bytes.toString("utf8");
      const checksum = createHash("sha256").update(bytes).digest("hex");
      verificarCandado(sql);
      if (tieneControlDeTransaccion(sql)) {
        throw new Error("La migración no debe incluir BEGIN, COMMIT ni ROLLBACK: la herramienta maneja la transacción.");
      }

      const inicio = Date.now();
      await ejecutarEnTransaccion(async (c) => {
        await c.query("SELECT pg_advisory_xact_lock(hashtext('public.schema_migrations'))");
        const existe = (await c.query("SELECT to_regclass('public.schema_migrations') IS NOT NULL AS existe")).rows[0].existe;
        if (existe) {
          const previa = await c.query(
            "SELECT version, checksum FROM public.schema_migrations WHERE version IN ($1, $2)",
            [version, version - 1],
          );
          const misma = previa.rows.find((r) => r.version === version);
          if (misma) {
            throw new Error(
              misma.checksum === checksum
                ? `V${archivo.slice(1, 4)} ya está aplicada.`
                : `V${archivo.slice(1, 4)} ya está aplicada con otro checksum: el archivo se editó después de aplicarlo.`,
            );
          }
          if (version > 1 && !previa.rows.some((r) => r.version === version - 1)) {
            throw new Error(`Falta aplicar la versión anterior (V${String(version - 1).padStart(3, "0")}).`);
          }
        } else if (version !== 1) {
          throw new Error("No existe public.schema_migrations: la primera migración debe ser V001 y crearla.");
        }

        await c.query(sql);

        await c.query(
          "INSERT INTO public.schema_migrations (version, nombre, checksum) VALUES ($1, $2, $3)",
          [version, archivo, checksum],
        );
      });

      return ok({ aplicada: archivo, version, checksum, duracionMs: Date.now() - inicio });
    } catch (err) {
      return fallo(err);
    }
  },
);

server.registerTool(
  "ejecutar_script",
  {
    description:
      `Base ${DESTINO.base}. ` +
      "Ejecuta un archivo de db/scripts/ (por ejemplo 001__limpieza_objetos_previos.sql) tal como está " +
      "confirmado en Git, en una sola transacción (todo o nada). No se registra en schema_migrations. " +
      "Pasa por el candado: un script con DROP necesita /* autorizado */ en el archivo.",
    inputSchema: {
      archivo: z.string().regex(/^\d{3}__[a-z0-9_]+\.sql$/, "Formato esperado: 001__descripcion.sql"),
    },
    annotations: { destructiveHint: true, openWorldHint: false },
  },
  async ({ archivo }) => {
    try {
      verificarDestino();
      const sql = leerArchivoConfirmado(`db/scripts/${archivo}`).toString("utf8");
      verificarCandado(sql);
      if (tieneControlDeTransaccion(sql)) {
        throw new Error("El script no debe incluir BEGIN, COMMIT ni ROLLBACK: la herramienta maneja la transacción.");
      }
      const inicio = Date.now();
      const resultado = await ejecutarEnTransaccion((c) => c.query(sql));
      const resumen = Array.isArray(resultado) ? resultado.map(resumir) : [resumir(resultado)];
      return ok({ ejecutado: archivo, duracionMs: Date.now() - inicio, resultados: resumen });
    } catch (err) {
      return fallo(err);
    }
  },
);

await server.connect(new StdioServerTransport());

const cerrar = async () => {
  await pool.end().catch(() => {});
  process.exit(0);
};
process.stdin.on("close", cerrar);
process.on("SIGINT", cerrar);
process.on("SIGTERM", cerrar);
