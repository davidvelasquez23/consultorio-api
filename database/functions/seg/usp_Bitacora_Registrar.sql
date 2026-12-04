/* seg.usp_Bitacora_Registrar
   Registro genérico en la bitácora. p_Detalle debe ser JSON válido o NULL
   (si no lo es, el cast a jsonb falla). Lo usa el login para LOGIN_FALLIDO
   (usuario inexistente, usuario o rol inactivo) y LOGIN_BLOQUEADO. Devuelve BitacoraId. */
CREATE OR REPLACE FUNCTION seg.usp_Bitacora_Registrar
(
    p_UsuarioId      integer      DEFAULT NULL,
    p_PantallaCodigo varchar(10)  DEFAULT NULL,
    p_Accion         varchar(30)  DEFAULT NULL,
    p_Entidad        varchar(100) DEFAULT NULL,
    p_EntidadId      bigint       DEFAULT NULL,
    p_Detalle        text         DEFAULT NULL,
    p_DireccionIp    varchar(45)  DEFAULT NULL
)
RETURNS bigint
LANGUAGE sql
AS $$
    INSERT INTO seg.Bitacora (UsuarioId, PantallaCodigo, Accion, Entidad, EntidadId, Detalle, DireccionIp)
    VALUES (p_UsuarioId, p_PantallaCodigo, p_Accion, p_Entidad, p_EntidadId, p_Detalle::jsonb, p_DireccionIp)
    RETURNING BitacoraId;
$$;
