// Pruebas del candado del MCP: npm run test:mcp
import assert from "node:assert/strict";
import { describe, it } from "node:test";
import { revisarSql, tieneControlDeTransaccion } from "./candado.mjs";

const bloquea = (sql, motivo) =>
  assert.ok(revisarSql(sql).includes(motivo), `debía bloquear (${motivo}): ${sql}`);
const permite = (sql) => assert.deepEqual(revisarSql(sql), [], `debía permitir: ${sql}`);

describe("TRUNCATE", () => {
  it("bloquea la sentencia TRUNCATE", () => {
    bloquea("TRUNCATE seg.bitacora", "TRUNCATE");
    bloquea("truncate table seg.bitacora;", "TRUNCATE");
    bloquea("SELECT 1; TRUNCATE ONLY seg.bitacora RESTART IDENTITY", "TRUNCATE");
    bloquea("DO $$ BEGIN IF true THEN TRUNCATE seg.bitacora; END IF; END $$", "TRUNCATE");
  });

  it("no confunde los triggers BEFORE/AFTER TRUNCATE", () => {
    permite("CREATE TRIGGER t BEFORE TRUNCATE ON seg.bitacora FOR EACH STATEMENT EXECUTE FUNCTION f()");
    permite("CREATE TRIGGER t AFTER TRUNCATE ON seg.bitacora FOR EACH STATEMENT EXECUTE FUNCTION f()");
    permite("create trigger t\n    before\n    truncate on seg.bitacora for each statement execute function f();");
    permite("CREATE TRIGGER t BEFORE INSERT OR UPDATE OR TRUNCATE ON x FOR EACH STATEMENT EXECUTE FUNCTION f()");
    permite("CREATE TRIGGER t AFTER DELETE OR TRUNCATE ON x FOR EACH STATEMENT EXECUTE FUNCTION f()");
  });

  it("un trigger no oculta un TRUNCATE real en el mismo texto", () => {
    bloquea("CREATE TRIGGER t BEFORE TRUNCATE ON x FOR EACH STATEMENT EXECUTE FUNCTION f(); TRUNCATE x;", "TRUNCATE");
  });
});

describe("DROP", () => {
  it("bloquea DROP y ALTER ... DROP", () => {
    bloquea("DROP TABLE x", "DROP (incluido ALTER ... DROP)");
    bloquea("ALTER TABLE x DROP COLUMN y", "DROP (incluido ALTER ... DROP)");
    bloquea("drop function f()", "DROP (incluido ALTER ... DROP)");
  });
});

describe("DELETE y UPDATE", () => {
  it("bloquean sin WHERE", () => {
    bloquea("DELETE FROM x", "DELETE sin WHERE");
    bloquea("UPDATE x SET a = 1", "UPDATE sin WHERE");
    bloquea("UPDATE ONLY s.x AS t SET a = 1", "UPDATE sin WHERE");
    bloquea("DELETE FROM x WHERE a = 1; DELETE FROM y", "DELETE sin WHERE");
  });

  it("permiten con WHERE", () => {
    permite("DELETE FROM x WHERE id = 1");
    permite("UPDATE x SET a = 1 WHERE id = 1");
    permite("UPDATE s.x t SET a = 1 WHERE t.id = 1");
  });

  it("no confunden ON DELETE, ON UPDATE, FOR UPDATE, DO UPDATE SET ni triggers BEFORE UPDATE", () => {
    permite("CREATE TABLE x (a int REFERENCES y ON DELETE CASCADE ON UPDATE CASCADE)");
    permite("SELECT * FROM x WHERE id = 1 FOR UPDATE");
    permite("INSERT INTO x VALUES (1) ON CONFLICT (a) DO UPDATE SET b = 2");
    permite("CREATE TRIGGER t BEFORE UPDATE OR DELETE ON x FOR EACH ROW EXECUTE FUNCTION f()");
  });
});

describe("comentarios, literales e identificadores", () => {
  it("ignora lo que no es código", () => {
    permite("SELECT 'DROP TABLE x; TRUNCATE y'");
    permite("-- DROP TABLE x\nSELECT 1");
    permite("/* TRUNCATE x */ SELECT 1");
    permite('SELECT "drop" FROM x');
    permite("SELECT E'it\\'s DROP'");
  });

  it("la marca /* autorizado */ permite todo", () => {
    permite("/* autorizado */ DROP TABLE x");
    permite("/* autorizado */ TRUNCATE x");
  });
});

describe("control de transacción", () => {
  it("detecta BEGIN/COMMIT/ROLLBACK de nivel superior", () => {
    assert.ok(tieneControlDeTransaccion("BEGIN; SELECT 1; COMMIT;"));
    assert.ok(tieneControlDeTransaccion("START TRANSACTION; SELECT 1;"));
    assert.ok(tieneControlDeTransaccion("SELECT 1;\nROLLBACK;"));
  });

  it("no confunde bloques PL/pgSQL", () => {
    assert.ok(!tieneControlDeTransaccion("CREATE FUNCTION f() RETURNS void LANGUAGE plpgsql AS $$ BEGIN PERFORM 1; END $$;"));
    assert.ok(!tieneControlDeTransaccion("DO $$ BEGIN NULL; END $$"));
  });
});
