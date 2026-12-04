/* seg.usp_Usuario_RegistrarAcceso
   SEG-01. Login exitoso: actualiza UltimoAcceso, reinicia el contador de intentos
   fallidos, limpia el bloqueo y registra LOGIN en la bitácora.
   Una función de PostgreSQL corre en una sola transacción: si algo falla, no queda nada a medias. */
CREATE OR REPLACE FUNCTION seg.usp_Usuario_RegistrarAcceso
(
    p_UsuarioId   integer,
    p_DireccionIp varchar(45) DEFAULT NULL
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_Ahora timestamp(0) := cfg.fn_Ahora();   -- hora de Honduras (una sola vez por ejecución)
BEGIN
    UPDATE  seg.Usuario
    SET     UltimoAcceso     = v_Ahora,
            IntentosFallidos = 0,
            BloqueadoHasta   = NULL
    WHERE   UsuarioId = p_UsuarioId;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'El usuario no existe.' USING ERRCODE = 'P0001';
    END IF;

    INSERT INTO seg.Bitacora (UsuarioId, PantallaCodigo, Accion, Entidad, EntidadId, Detalle, DireccionIp)
    VALUES (p_UsuarioId, 'SEG-01', 'LOGIN', 'seg.Usuario', p_UsuarioId, NULL, p_DireccionIp);
END;
$$;
