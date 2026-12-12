// Base a la que se conecta cada servidor MCP. El mismo archivo (mcp/postgres.mjs) sirve para los dos:
//   postgres          DATABASE_URL          base clinica_kw1m (producción)
//   postgres-pruebas  DATABASE_URL_PRUEBAS  base consultorio_pruebas (argumento --pruebas)
// Candado de nombres: el de pruebas solo acepta una base terminada en "_pruebas" y el otro nunca la acepta, para
// que una URL en la variable equivocada no mande una sentencia a la base que no es.

export const SUFIJO_PRUEBAS = "_pruebas";

export function destino(argumentos) {
  return argumentos.includes("--pruebas")
    ? { pruebas: true, variable: "DATABASE_URL_PRUEBAS", servidor: "postgres-pruebas", base: "consultorio_pruebas (pruebas)" }
    : { pruebas: false, variable: "DATABASE_URL", servidor: "postgres-consultorio", base: "clinica_kw1m" };
}

/** Motivo por el que la URL no sirve para ese destino, sin mostrar ninguna parte de ella; null si sirve. */
export function motivoDeRechazo(url, { pruebas, variable }) {
  if (!url) return `${variable} no está definida (ni en el .env del backend ni en el entorno).`;
  let nombre;
  try {
    nombre = decodeURIComponent(new URL(url).pathname.replace(/^\//, ""));
  } catch {
    return `${variable} no tiene un formato válido.`;
  }
  const esDePruebas = nombre.endsWith(SUFIJO_PRUEBAS) && nombre.length > SUFIJO_PRUEBAS.length;
  if (pruebas && !esDePruebas) return `${variable} debe apuntar a una base cuyo nombre termine en ${SUFIJO_PRUEBAS}.`;
  if (!pruebas && esDePruebas) return `${variable} apunta a una base de pruebas: va en DATABASE_URL_PRUEBAS.`;
  return null;
}
