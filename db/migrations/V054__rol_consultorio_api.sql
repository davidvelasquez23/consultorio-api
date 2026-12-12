-- Fase 10 (parte B): rol de permisos mínimos para la API (especificación §10.2).
--
-- consultorio_api nace SIN ingreso y sin contraseña. El usuario se los pone después, fuera de Git
-- (docs/produccion.md). Hasta entonces nada cambia: la API sigue con el rol actual.
--
-- Qué puede: usar los esquemas, ejecutar las funciones y las secuencias, leer las tablas y escribir solo donde
-- escriben las funciones de la aplicación (son SECURITY INVOKER: corren con los permisos de quien llama).
-- Qué no puede: crear, alterar o borrar objetos, vaciar tablas, modificar o borrar la bitácora y los movimientos,
-- ni tocar el control de migraciones. DELETE solo en las siete tablas de "Eliminar historial clínico" (CLI-05).
--
-- Los roles son de toda la instancia: si ya existe (por la otra base), solo se dan los permisos en esta.
-- Una tabla nueva necesita su GRANT en su propia migración (lo comprueba RolApiBaseTests).

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'consultorio_api') THEN
        CREATE ROLE consultorio_api NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
    END IF;
END
$$;

GRANT USAGE ON SCHEMA seg, cfg, cat, pac, cli, inv, fac, egr, rep TO consultorio_api;
GRANT SELECT ON ALL TABLES IN SCHEMA seg, cfg, cat, pac, cli, inv, fac, egr, rep TO consultorio_api;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA seg, cfg, cat, pac, cli, inv, fac, egr, rep TO consultorio_api;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA seg, cfg, cat, pac, cli, inv, fac, egr, rep TO consultorio_api;

-- Se crean y cambian de estado (UPDATE también hace falta para los bloqueos FOR UPDATE y FOR SHARE)
GRANT INSERT, UPDATE ON
    seg.usuario, seg.usuario_sucursal, seg.rol, seg.rol_permiso,
    cfg.sucursal, cfg.cai, cfg.cierre_mes,
    cat.categoria_articulo, cat.articulo, cat.servicio, cat.medico, cat.forma_pago, cat.categoria_gasto, cat.proveedor,
    pac.paciente, pac.cita,
    cli.antecedente, cli.atencion, cli.receta, cli.adjunto, cli.constancia,
    inv.existencia, inv.compra,
    fac.documento, fac.caja_sesion, fac.caja_salida,
    egr.egreso, egr.egreso_comprobante, egr.consumo
TO consultorio_api;

-- Filas fijas: solo se modifican
GRANT UPDATE ON cfg.consultorio, cfg.parametro, cfg.tipo_documento, cat.impuesto, inv.ajuste_correlativo TO consultorio_api;

-- Solo se agregan: nunca se modifican
GRANT INSERT ON
    seg.bitacora,
    cfg.tipo_documento_cambio, cfg.cierre_mes_historial,
    cli.nota_aclaratoria, cli.receta_linea,
    inv.movimiento, inv.ajuste, inv.ajuste_linea, inv.compra_linea,
    fac.documento_linea, fac.documento_pago, fac.caja_cierre_detalle,
    egr.consumo_linea
TO consultorio_api;

-- Eliminar historial clínico (CLI-05): la única operación de la aplicación que borra
GRANT DELETE ON
    cli.receta_linea, cli.receta, cli.nota_aclaratoria, cli.constancia, cli.adjunto, cli.atencion, cli.antecedente
TO consultorio_api;
