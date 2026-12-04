/* 002_seg_usuario_admin.sql – Usuario administrador inicial (usuario: admin).
   Solo se guarda el hash BCrypt (factor 12) de la contraseña, nunca el texto.
   DebeCambiarContrasena = true, como en el proyecto original.
   Idempotente: si el usuario ya existe no se modifica (no se sobrescribe la contraseña). */
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM seg.Usuario WHERE lower(NombreUsuario) = 'admin') THEN
        INSERT INTO seg.Usuario (NombreUsuario, NombreCompleto, Correo, ContrasenaHash, RolId, DebeCambiarContrasena)
        SELECT  'admin',
                'Administrador del sistema',
                NULL,
                '$2a$12$RB0Jco75AGeiBjk0hfXYqu5ufmQU5Pg2qwm7v6cSHg8sgdFTsxwg2',
                r.RolId,
                true
        FROM    seg.Rol r
        WHERE   r.Nombre = 'Administrador';

        IF NOT FOUND THEN
            RAISE EXCEPTION 'No existe el rol Administrador. Ejecute primero 001_seg_roles.sql.';
        END IF;
    END IF;
END
$$;
