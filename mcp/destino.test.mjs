// Candado de nombres de los dos servidores MCP. URLs inventadas.
import assert from "node:assert/strict";
import { describe, it } from "node:test";
import { destino, motivoDeRechazo } from "./destino.mjs";

const url = (base) => `postgresql://u_ficticio:clave_y@db.ejemplo.test/${base}?sslmode=require`;
const real = destino([]);
const pruebas = destino(["--pruebas"]);

describe("destino", () => {
  it("cada servidor lee su propia variable", () => {
    assert.equal(real.variable, "DATABASE_URL");
    assert.equal(pruebas.variable, "DATABASE_URL_PRUEBAS");
  });

  it("acepta la base que le toca", () => {
    assert.equal(motivoDeRechazo(url("clinica_kw1m"), real), null);
    assert.equal(motivoDeRechazo(url("consultorio_pruebas"), pruebas), null);
  });

  it("rechaza la base del otro, una URL inválida y la variable vacía, sin mostrar la URL", () => {
    const motivos = [
      motivoDeRechazo(url("consultorio_pruebas"), real),
      motivoDeRechazo(url("clinica_kw1m"), pruebas),
      motivoDeRechazo(url("_pruebas"), pruebas),
      motivoDeRechazo(url("otra?x=consultorio_pruebas"), pruebas),
      motivoDeRechazo("clave_y sin formato", pruebas),
      motivoDeRechazo(undefined, pruebas),
      motivoDeRechazo(undefined, real),
    ];
    for (const m of motivos) {
      assert.ok(m);
      assert.ok(!/clave_y|u_ficticio|ejemplo\.test/.test(m), m);
    }
  });
});
