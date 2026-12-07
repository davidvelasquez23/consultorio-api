// Candado de sentencias peligrosas del MCP de PostgreSQL.
// Rechaza DROP (incluido ALTER ... DROP), TRUNCATE, y DELETE o UPDATE sin WHERE,
// salvo que el texto lleve el comentario /* autorizado */.
// Es una barrera contra errores, no una frontera de seguridad: el agente solo agrega
// /* autorizado */ cuando el usuario lo autoriza explícitamente.

const MARCA_AUTORIZADO = /\/\*\s*autorizado\s*\*\//i;

/**
 * Quita comentarios (-- y bloque, anidados), literales de texto ('...', E'...')
 * e identificadores entre comillas dobles, para que el análisis vea solo el código.
 * El contenido de los bloques $$ ... $$ se conserva: es código PL/pgSQL.
 */
export function limpiarSql(sql) {
  let salida = "";
  let i = 0;
  const n = sql.length;
  while (i < n) {
    const c = sql[i];
    const sig = sql[i + 1];
    if (c === "-" && sig === "-") {
      while (i < n && sql[i] !== "\n") i++;
      salida += " ";
    } else if (c === "/" && sig === "*") {
      let nivel = 1;
      i += 2;
      while (i < n && nivel > 0) {
        if (sql[i] === "/" && sql[i + 1] === "*") { nivel++; i += 2; }
        else if (sql[i] === "*" && sql[i + 1] === "/") { nivel--; i += 2; }
        else i++;
      }
      salida += " ";
    } else if (c === "'") {
      const escapes = i > 0 && /[eE]/.test(sql[i - 1]);
      i++;
      while (i < n) {
        if (escapes && sql[i] === "\\") { i += 2; continue; }
        if (sql[i] === "'") {
          if (sql[i + 1] === "'") { i += 2; continue; }
          i++;
          break;
        }
        i++;
      }
      salida += "''";
    } else if (c === '"') {
      i++;
      while (i < n) {
        if (sql[i] === '"') {
          if (sql[i + 1] === '"') { i += 2; continue; }
          i++;
          break;
        }
        i++;
      }
      salida += '"x"';
    } else {
      salida += c;
      i++;
    }
  }
  return salida;
}

/** Texto desde la posición dada hasta el siguiente ';' (o el final). */
function hastaFinDeSentencia(texto, desde) {
  const fin = texto.indexOf(";", desde);
  return texto.slice(desde, fin === -1 ? texto.length : fin);
}

/**
 * Devuelve la lista de motivos por los que la sentencia está bloqueada.
 * Lista vacía = permitida.
 */
export function revisarSql(sql) {
  if (MARCA_AUTORIZADO.test(sql)) return [];

  const codigo = limpiarSql(sql);
  const motivos = new Set();

  if (/\bDROP\b/i.test(codigo)) motivos.add("DROP (incluido ALTER ... DROP)");
  // TRUNCATE como sentencia. No cuenta como evento de un trigger:
  // BEFORE TRUNCATE, AFTER TRUNCATE o la lista de eventos (INSERT OR ... OR TRUNCATE).
  for (const m of codigo.matchAll(/\bTRUNCATE\b/gi)) {
    const anterior = codigo.slice(0, m.index).match(/([A-Za-z_]+)\s*$/)?.[1]?.toUpperCase();
    if (!["BEFORE", "AFTER", "OR"].includes(anterior)) motivos.add("TRUNCATE");
  }

  for (const m of codigo.matchAll(/\bDELETE\s+FROM\b/gi)) {
    if (!/\bWHERE\b/i.test(hastaFinDeSentencia(codigo, m.index))) motivos.add("DELETE sin WHERE");
  }

  // UPDATE <tabla> [AS alias] SET ... (no confunde ON UPDATE, FOR UPDATE ni DO UPDATE SET)
  const update = /\bUPDATE\s+(?:ONLY\s+)?(?:"x"|[\w$]+)(?:\.(?:"x"|[\w$]+))*\s*\*?(?:\s+(?:AS\s+)?(?!SET\b)[\w$]+)?\s+SET\b/gi;
  for (const m of codigo.matchAll(update)) {
    if (!/\bWHERE\b/i.test(hastaFinDeSentencia(codigo, m.index))) motivos.add("UPDATE sin WHERE");
  }

  return [...motivos];
}

/**
 * Detecta control de transacción de nivel superior (BEGIN; COMMIT; ROLLBACK; START TRANSACTION),
 * que rompería el "todo o nada" de un archivo. No mira END; porque cierra bloques PL/pgSQL.
 */
export function tieneControlDeTransaccion(sql) {
  const codigo = limpiarSql(sql);
  return /(^|;)\s*(BEGIN(\s+(WORK|TRANSACTION))?|START\s+TRANSACTION|COMMIT|ROLLBACK)\s*(;|$)/i.test(codigo);
}
