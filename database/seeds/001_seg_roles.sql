/* 001_seg_roles.sql – Roles iniciales. Idempotente: solo inserta los que faltan.
   Administrador es el rol de sistema (EsSistema = true). */
INSERT INTO seg.Rol (Nombre, Descripcion, EsSistema)
SELECT s.Nombre, s.Descripcion, s.EsSistema
FROM (VALUES
    ('Administrador', 'Acceso total al sistema',              true),
    ('Médico',        'Expediente clínico, recetas y agenda', false),
    ('Recepción',     'Pacientes y agenda de citas',          false),
    ('Cajero',        'Facturación y cobros',                 false)
) AS s (Nombre, Descripcion, EsSistema)
WHERE NOT EXISTS (SELECT 1 FROM seg.Rol r WHERE r.Nombre = s.Nombre);

/* El rol Administrador siempre es de sistema */
UPDATE seg.Rol SET EsSistema = true WHERE Nombre = 'Administrador' AND EsSistema = false;
