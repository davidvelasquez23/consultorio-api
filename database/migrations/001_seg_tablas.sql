/* =============================================================================
   001_seg_tablas.sql
   Esquemas cfg y seg, hora de Honduras y tablas de seguridad usadas por el login.
   Idempotente: se puede ejecutar varias veces sin error ni duplicados.
   Adaptado de proyecto-clinica/database/migrations/001_seg_tablas.sql (SQL Server) a PostgreSQL,
   incluyendo las columnas que agregó 002_seg_fase2.sql (Rol.EsSistema, Usuario.VersionSesion).
   ============================================================================= */

/* ---------- Esquemas ---------- */
CREATE SCHEMA IF NOT EXISTS cfg;
CREATE SCHEMA IF NOT EXISTS seg;

/* ---------- cfg.fn_Ahora: fecha y hora actual de Honduras (UTC-6, sin horario de verano) ---------- */
CREATE OR REPLACE FUNCTION cfg.fn_Ahora()
RETURNS timestamp(0)
LANGUAGE sql
STABLE
AS $$
    SELECT (now() AT TIME ZONE 'America/Tegucigalpa')::timestamp(0);
$$;

/* ---------- seg.Rol ---------- */
CREATE TABLE IF NOT EXISTS seg.Rol
(
    RolId                 integer       GENERATED ALWAYS AS IDENTITY,
    Nombre                varchar(50)   NOT NULL,
    Descripcion           varchar(200)  NULL,
    Activo                boolean       NOT NULL DEFAULT true,
    EsSistema             boolean       NOT NULL DEFAULT false,
    FechaCreacion         timestamp(0)  NOT NULL DEFAULT cfg.fn_Ahora(),
    UsuarioCreacionId     integer       NULL,
    FechaModificacion     timestamp(0)  NULL,
    UsuarioModificacionId integer       NULL,
    CONSTRAINT PK_Rol PRIMARY KEY (RolId),
    CONSTRAINT UQ_Rol_Nombre UNIQUE (Nombre)
);

/* ---------- seg.Usuario ---------- */
CREATE TABLE IF NOT EXISTS seg.Usuario
(
    UsuarioId             integer       GENERATED ALWAYS AS IDENTITY,
    NombreUsuario         varchar(50)   NOT NULL,
    NombreCompleto        varchar(150)  NOT NULL,
    Correo                varchar(150)  NULL,
    ContrasenaHash        varchar(100)  NOT NULL,
    RolId                 integer       NOT NULL,
    DebeCambiarContrasena boolean       NOT NULL DEFAULT true,
    VersionSesion         integer       NOT NULL DEFAULT 1,
    UltimoAcceso          timestamp(0)  NULL,
    IntentosFallidos      integer       NOT NULL DEFAULT 0,
    BloqueadoHasta        timestamp(0)  NULL,
    Activo                boolean       NOT NULL DEFAULT true,
    FechaCreacion         timestamp(0)  NOT NULL DEFAULT cfg.fn_Ahora(),
    UsuarioCreacionId     integer       NULL,
    FechaModificacion     timestamp(0)  NULL,
    UsuarioModificacionId integer       NULL,
    CONSTRAINT PK_Usuario PRIMARY KEY (UsuarioId),
    CONSTRAINT FK_Usuario_Rol FOREIGN KEY (RolId) REFERENCES seg.Rol (RolId),
    CONSTRAINT FK_Usuario_UsuarioCreacion FOREIGN KEY (UsuarioCreacionId) REFERENCES seg.Usuario (UsuarioId),
    CONSTRAINT FK_Usuario_UsuarioModificacion FOREIGN KEY (UsuarioModificacionId) REFERENCES seg.Usuario (UsuarioId),
    CONSTRAINT CK_Usuario_IntentosFallidos CHECK (IntentosFallidos >= 0)
);

/* Nombre de usuario único sin distinguir mayúsculas (como la intercalación de SQL Server) */
CREATE UNIQUE INDEX IF NOT EXISTS UQ_Usuario_NombreUsuario ON seg.Usuario (lower(NombreUsuario));
CREATE INDEX IF NOT EXISTS IX_Usuario_RolId ON seg.Usuario (RolId);

/* FKs de auditoría de seg.Rol (se agregan después porque Usuario se crea después de Rol) */
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_rol_usuariocreacion') THEN
        ALTER TABLE seg.Rol ADD CONSTRAINT FK_Rol_UsuarioCreacion
            FOREIGN KEY (UsuarioCreacionId) REFERENCES seg.Usuario (UsuarioId);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_rol_usuariomodificacion') THEN
        ALTER TABLE seg.Rol ADD CONSTRAINT FK_Rol_UsuarioModificacion
            FOREIGN KEY (UsuarioModificacionId) REFERENCES seg.Usuario (UsuarioId);
    END IF;
END
$$;

/* ---------- seg.Bitacora ---------- */
CREATE TABLE IF NOT EXISTS seg.Bitacora
(
    BitacoraId     bigint        GENERATED ALWAYS AS IDENTITY,
    Fecha          timestamp(0)  NOT NULL DEFAULT cfg.fn_Ahora(),
    UsuarioId      integer       NULL,   -- NULL: intento de login con un usuario inexistente
    PantallaCodigo varchar(10)   NULL,
    Accion         varchar(30)   NOT NULL,
    Entidad        varchar(100)  NULL,
    EntidadId      bigint        NULL,
    Detalle        jsonb         NULL,   -- jsonb ya garantiza que sea JSON válido
    DireccionIp    varchar(45)   NULL,
    CONSTRAINT PK_Bitacora PRIMARY KEY (BitacoraId),
    CONSTRAINT FK_Bitacora_Usuario FOREIGN KEY (UsuarioId) REFERENCES seg.Usuario (UsuarioId)
);

CREATE INDEX IF NOT EXISTS IX_Bitacora_Fecha ON seg.Bitacora (Fecha);
CREATE INDEX IF NOT EXISTS IX_Bitacora_UsuarioId_Fecha ON seg.Bitacora (UsuarioId, Fecha);
