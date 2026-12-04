/* seg.usp_Usuario_RegistrarIntentoFallido
   SEG-01. Contraseña incorrecta para un usuario existente.
   - Si el usuario no está bloqueado: suma 1 a IntentosFallidos y registra LOGIN_FALLIDO.
     Al llegar a p_MaxIntentos: fija BloqueadoHasta = ahora + p_MinutosBloqueo, reinicia el
     contador a 0 (al vencer el bloqueo vuelve a tener p_MaxIntentos intentos) y registra LOGIN_BLOQUEADO.
   - Si ya está bloqueado (por ejemplo, dos peticiones simultáneas): no suma y registra LOGIN_BLOQUEADO.
   Todo es atómico: el UPDATE con condición bloquea la fila y evita carreras entre peticiones concurrentes.
   Devuelve: IntentosFallidos (número del intento registrado) y BloqueadoHasta (NULL si no quedó bloqueado). */
CREATE OR REPLACE FUNCTION seg.usp_Usuario_RegistrarIntentoFallido
(
    p_UsuarioId      integer,
    p_MaxIntentos    integer     DEFAULT 5,
    p_MinutosBloqueo integer     DEFAULT 15,
    p_DireccionIp    varchar(45) DEFAULT NULL
)
RETURNS TABLE (IntentosFallidos integer, BloqueadoHasta timestamp(0))
LANGUAGE plpgsql
AS $$
#variable_conflict use_column
DECLARE
    v_Ahora          timestamp(0) := cfg.fn_Ahora();
    v_Intentos       integer;
    v_BloqueadoHasta timestamp(0);
BEGIN
    IF p_MaxIntentos < 1 OR p_MinutosBloqueo < 1 THEN
        RAISE EXCEPTION 'Parámetros de bloqueo inválidos.' USING ERRCODE = 'P0001';
    END IF;

    /* Suma el intento solo si el usuario no está bloqueado en este momento */
    UPDATE  seg.Usuario u
    SET     IntentosFallidos = u.IntentosFallidos + 1
    WHERE   u.UsuarioId = p_UsuarioId
      AND   (u.BloqueadoHasta IS NULL OR u.BloqueadoHasta <= v_Ahora)
    RETURNING u.IntentosFallidos INTO v_Intentos;

    IF NOT FOUND THEN
        /* Ya estaba bloqueado (o no existe) */
        SELECT  u.IntentosFallidos, u.BloqueadoHasta
        INTO    v_Intentos, v_BloqueadoHasta
        FROM    seg.Usuario u
        WHERE   u.UsuarioId = p_UsuarioId;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'El usuario no existe.' USING ERRCODE = 'P0001';
        END IF;

        INSERT INTO seg.Bitacora (UsuarioId, PantallaCodigo, Accion, Entidad, EntidadId, Detalle, DireccionIp)
        VALUES (p_UsuarioId, 'SEG-01', 'LOGIN_BLOQUEADO', 'seg.Usuario', p_UsuarioId,
                jsonb_build_object('motivo', 'INTENTO_DURANTE_BLOQUEO', 'bloqueadoHasta', v_BloqueadoHasta),
                p_DireccionIp);
    ELSE
        INSERT INTO seg.Bitacora (UsuarioId, PantallaCodigo, Accion, Entidad, EntidadId, Detalle, DireccionIp)
        VALUES (p_UsuarioId, 'SEG-01', 'LOGIN_FALLIDO', 'seg.Usuario', p_UsuarioId,
                jsonb_build_object('motivo', 'CONTRASENA_INCORRECTA', 'intento', v_Intentos, 'maximo', p_MaxIntentos),
                p_DireccionIp);

        IF v_Intentos >= p_MaxIntentos THEN
            v_BloqueadoHasta := v_Ahora + make_interval(mins => p_MinutosBloqueo);

            UPDATE  seg.Usuario u
            SET     IntentosFallidos = 0,
                    BloqueadoHasta   = v_BloqueadoHasta
            WHERE   u.UsuarioId = p_UsuarioId;

            INSERT INTO seg.Bitacora (UsuarioId, PantallaCodigo, Accion, Entidad, EntidadId, Detalle, DireccionIp)
            VALUES (p_UsuarioId, 'SEG-01', 'LOGIN_BLOQUEADO', 'seg.Usuario', p_UsuarioId,
                    jsonb_build_object('motivo', 'BLOQUEO_APLICADO', 'intentos', v_Intentos,
                                       'minutos', p_MinutosBloqueo, 'bloqueadoHasta', v_BloqueadoHasta),
                    p_DireccionIp);
        END IF;
    END IF;

    RETURN QUERY SELECT v_Intentos, v_BloqueadoHasta;
END;
$$;
