// Aplica los scripts de database/ en PostgreSQL usando DATABASE_URL del .env del proyecto.
// Orden: migrations → functions → seeds (cada carpeta en orden alfabético). Todos son idempotentes.
// El MCP de Postgres es de solo lectura; este runner es el que crea y modifica objetos.
import { readdirSync, readFileSync, statSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";
import pg from "pg";

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, "..");
process.loadEnvFile(path.join(root, ".env"));

if (!process.env.DATABASE_URL) {
  console.error("DATABASE_URL no está definida en .env");
  process.exit(1);
}

const listar = (dir) =>
  readdirSync(dir)
    .sort()
    .flatMap((n) => {
      const p = path.join(dir, n);
      return statSync(p).isDirectory() ? listar(p) : n.endsWith(".sql") ? [p] : [];
    });

const archivos = ["migrations", "functions", "seeds"].flatMap((d) => listar(path.join(here, d)));

const client = new pg.Client({ connectionString: process.env.DATABASE_URL });
await client.connect();
try {
  for (const f of archivos) {
    process.stdout.write(`→ ${path.relative(here, f)} ... `);
    await client.query("BEGIN");
    try {
      await client.query(readFileSync(f, "utf8"));
      await client.query("COMMIT");
      console.log("ok");
    } catch (e) {
      await client.query("ROLLBACK");
      console.log("ERROR");
      throw e;
    }
  }
} finally {
  await client.end();
}
