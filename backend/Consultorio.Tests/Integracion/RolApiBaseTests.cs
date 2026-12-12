using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Rol de permisos mínimos de la API (V054) y base de pruebas (V053). Solo mira el catálogo: si una función nueva
/// escribe en una tabla sin su GRANT, o el rol tiene un permiso que ninguna función usa, falla.
/// </summary>
public sealed class RolApiBaseTests
{
    private const string Esquemas = "('seg','cfg','cat','pac','cli','inv','fac','egr','rep')";

    [Fact]
    public async Task El_rol_escribe_justo_donde_escriben_las_funciones()
    {
        await using var db = await DbPrueba.AbrirAsync();

        // seg.rol_permiso se agrega a mano: su UPDATE va en ON CONFLICT … DO UPDATE, que no nombra la tabla
        var diferencias = await db.QueryAsync<string>(
            $"""
            WITH necesarios AS (
                SELECT DISTINCT upper(split_part(regexp_replace(m[1], '\s+', ' ', 'g'), ' ', 1)) AS op, lower(m[2]) AS tabla
                FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace,
                     LATERAL regexp_matches(p.prosrc,
                         '(INSERT\s+INTO|UPDATE|DELETE\s+FROM)\s+((?:seg|cfg|cat|pac|cli|inv|fac|egr|rep)\.[a-z_]+)', 'gi') m
                WHERE n.nspname IN {Esquemas}
                UNION
                SELECT 'UPDATE', 'seg.rol_permiso'
            ), permisos AS (
                SELECT o.op, n.nspname || '.' || c.relname AS tabla, has_table_privilege('consultorio_api', c.oid, o.op) AS tiene
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                CROSS JOIN unnest(ARRAY['INSERT', 'UPDATE', 'DELETE', 'TRUNCATE']) AS o (op)
                WHERE c.relkind = 'r' AND n.nspname IN {Esquemas}
            )
            SELECT p.tabla || ': ' || p.op || CASE WHEN p.tiene THEN ' sobra' ELSE ' falta' END
            FROM permisos p LEFT JOIN necesarios x ON x.tabla = p.tabla AND x.op = p.op
            WHERE p.tiene IS DISTINCT FROM (x.tabla IS NOT NULL)
            """);

        Assert.Empty(diferencias);
    }

    [Fact]
    public async Task El_rol_lee_y_ejecuta_todo_pero_no_crea_objetos_ni_ve_las_migraciones()
    {
        await using var db = await DbPrueba.AbrirAsync();

        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"""
            SELECT (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE c.relkind = 'r' AND n.nspname IN {Esquemas} AND NOT has_table_privilege('consultorio_api', c.oid, 'SELECT'))
                 + (SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                    WHERE n.nspname IN {Esquemas} AND NOT has_function_privilege('consultorio_api', p.oid, 'EXECUTE'))
                 + (SELECT count(*) FROM pg_namespace n
                    WHERE n.nspname IN {Esquemas} AND has_schema_privilege('consultorio_api', n.oid, 'CREATE'))
            """));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_table_privilege('consultorio_api', 'public.schema_migrations', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>(
            "SELECT rolsuper OR rolcreaterole OR rolcreatedb FROM pg_roles WHERE rolname = 'consultorio_api'"));
    }

    [Fact]
    public async Task La_excepcion_de_limpieza_de_las_pruebas_solo_vale_en_la_base_de_pruebas()
    {
        await using var db = await DbPrueba.AbrirAsync();

        Assert.True(await db.ScalarAsync<bool>("SELECT cfg.fn_es_base_de_pruebas()"));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc
            WHERE prosrc LIKE '%limpiando_pruebas_concurrencia%' AND prosrc LIKE '%AND cfg.fn_es_base_de_pruebas()%'
            """));
    }
}
