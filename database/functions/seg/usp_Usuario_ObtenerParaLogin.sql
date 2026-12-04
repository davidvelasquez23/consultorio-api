/* seg.usp_Usuario_ObtenerParaLogin
   SEG-01. Devuelve los datos necesarios para autenticar a un usuario.
   La contraseña se verifica en .NET (BCrypt); aquí solo se lee el hash.
   EstaBloqueado se calcula con la hora de Honduras (cfg.fn_Ahora).
   El nombre de usuario se compara sin distinguir mayúsculas (como en SQL Server). */
CREATE OR REPLACE FUNCTION seg.usp_Usuario_ObtenerParaLogin(p_NombreUsuario varchar(50))
RETURNS TABLE
(
    UsuarioId             integer,
    NombreUsuario         varchar,
    NombreCompleto        varchar,
    Correo                varchar,
    ContrasenaHash        varchar,
    RolId                 integer,
    RolNombre             varchar,
    Activo                boolean,
    RolActivo             boolean,
    DebeCambiarContrasena boolean,
    VersionSesion         integer,
    IntentosFallidos      integer,
    BloqueadoHasta        timestamp(0),
    EstaBloqueado         boolean
)
LANGUAGE sql
STABLE
AS $$
    SELECT  u.UsuarioId,
            u.NombreUsuario,
            u.NombreCompleto,
            u.Correo,
            u.ContrasenaHash,
            u.RolId,
            r.Nombre,
            u.Activo,
            r.Activo,
            u.DebeCambiarContrasena,
            u.VersionSesion,
            u.IntentosFallidos,
            u.BloqueadoHasta,
            COALESCE(u.BloqueadoHasta > cfg.fn_Ahora(), false)
    FROM    seg.Usuario u
            INNER JOIN seg.Rol r ON r.RolId = u.RolId
    WHERE   lower(u.NombreUsuario) = lower(p_NombreUsuario);
$$;
