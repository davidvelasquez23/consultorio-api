-- V004: roles iniciales y administrador inicial (D6).
-- Roles de la especificación §4.1 (SEG-03). Solo el Administrador es de sistema.
-- El administrador lleva solo el hash BCrypt (factor 12) de una contraseña temporal
-- que se entregó únicamente en la conversación; nunca está en Git. Debe cambiarla
-- en el primer ingreso (debe_cambiar_contrasena = true; SEG-05 llega en la Fase 2).

INSERT INTO seg.rol (nombre, descripcion, es_sistema)
VALUES ('Administrador', 'Administrador de sistema: acceso completo a la configuración y la seguridad.', true),
       ('Médico',        'Atiende pacientes y lleva el expediente clínico.', false),
       ('Recepción',     'Pacientes y agenda.', false),
       ('Cajero',        'Facturación y caja.', false)
ON CONFLICT DO NOTHING;

INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, debe_cambiar_contrasena)
SELECT 'admin', 'Administrador del sistema',
       '$2a$12$yeq5oIwhsQ/B4hx0B2ITjuuAFJ7UBQB39ubqtiY.rx7umAbUR1r1e',
       r.rol_id, true
FROM seg.rol r
WHERE r.nombre = 'Administrador'
ON CONFLICT DO NOTHING;

INSERT INTO seg.bitacora (usuario_id, pantalla_codigo, accion, entidad, entidad_id, detalle)
SELECT u.usuario_id, 'SEG-02', 'CREAR', 'seg.usuario', u.usuario_id,
       jsonb_build_object('origen', 'V004__seg_seed_inicial.sql', 'nombreUsuario', u.nombre_usuario)
FROM seg.usuario u
WHERE u.nombre_usuario = 'admin';
