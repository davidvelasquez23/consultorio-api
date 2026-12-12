# Producción: procedimientos

> Pasos para el usuario y el agente en la Fase 10 (`docs/plan.md`). Las contraseñas nunca van en el chat, en Git ni en
> este archivo: las crea y las guarda el usuario.

## 1. Credencial de la base (parte C)

Render no cambia la contraseña del usuario de la base: crea uno nuevo, y el anterior sigue valiendo hasta que se borra.

1. Dashboard → base → Info → Credential Rotation → **New default credential**.
2. Actualizar `DATABASE_URL` en el `.env` del backend y `ConnectionStrings:Consultorio` en `conexion.local.json`. Recargar VS Code.
3. El agente comprueba con el MCP que el usuario nuevo puede modificar los objetos (pertenece al rol dueño):
   `SELECT DISTINCT pg_has_role(current_user, relowner, 'MEMBER') FROM pg_class WHERE relnamespace = 'seg'::regnamespace;`
   Si sale falso, **no borrar el anterior**: primero hay que darle la pertenencia.
4. Poner en Render la conexión de la API (sección 2), redesplegar y entrar a la aplicación.
5. Comprobar que nadie usa el usuario anterior (`pg_stat_activity`) y borrarlo en el Dashboard.

## 2. Usuario de la API con permisos mínimos (parte C)

V054 creó el rol `consultorio_api` con sus permisos, pero sin ingreso ni contraseña.

1. El usuario, con un cliente de SQL conectado a `clinica_kw1m` con la credencial principal:
   `ALTER ROLE consultorio_api LOGIN PASSWORD '<contraseña larga generada>';`
2. En Render, `DATABASE_URL` de la API: la URL **interna**, con `consultorio_api` y esa contraseña. Si la contraseña tiene símbolos, van codificados; lo más simple es usar solo letras y números.
3. Redesplegar y recorrer la aplicación. Un error 500 nuevo en una pantalla puede ser un permiso que falta: se corrige con una migración.

La credencial principal queda solo para el MCP (migraciones).

## 3. Base de pruebas `consultorio_pruebas` (cuando la base esté en plan de pago)

Va en la misma instancia que producción (decisión del usuario), con su propio rol, que no es dueño de nada en
`clinica_kw1m` y tiene un tope de conexiones.

1. El agente, con el OK del usuario y el MCP `postgres`, una sentencia por llamada:
   ```sql
   CREATE ROLE consultorio_pruebas NOLOGIN CONNECTION LIMIT 40;
   GRANT consultorio_pruebas TO CURRENT_USER WITH SET TRUE;
   CREATE DATABASE consultorio_pruebas OWNER consultorio_pruebas;
   ```
2. El usuario, con un cliente de SQL y la credencial principal:
   `ALTER ROLE consultorio_pruebas LOGIN PASSWORD '<otra contraseña>';`
3. El usuario arma la URL externa con ese usuario, esa contraseña y la base `consultorio_pruebas`, y la pone en:
   - `.env` del backend: `DATABASE_URL_PRUEBAS=…`
   - `conexion.local.json`: `ConnectionStrings:Pruebas`
4. Recargar VS Code. Aparece el MCP `postgres-pruebas`.
5. El agente aplica V001 en adelante con `postgres-pruebas` y corre todas las pruebas. Pueden aparecer pruebas que
   dependían de datos de la otra base (artículos, servicios, médicos): se corrigen en la prueba.

**Riesgo conocido:** la instancia comparte memoria y conexiones. En la Fase 8A una corrida completa hizo que el servidor
entrara en recuperación, y eso corta también a producción. Las pruebas van con 4 en paralelo y, con la clínica
operando, se corren **fuera del horario de atención**.

**Candado:** las pruebas leen solo `ConnectionStrings:Pruebas` y se omiten si la base es `clinica_kw1m` o no termina en
`_pruebas` (`CandadoPruebas`). Los dos MCP rechazan la base del otro (`mcp/destino.mjs`).

Una migración nueva se aplica y se prueba primero en `consultorio_pruebas`, y después en `clinica_kw1m`.

## 4. Migraciones y despliegue

- El despliegue no ejecuta migraciones. Las que agregan objetos se aplican **antes** de publicar; las que quitan, **después**, cuando la API publicada ya no los usa.
- `render.yaml` no fija el plan (Render conserva el del Dashboard) y usa `/health` como comprobación de salud.

## 5. Comprobaciones en Render después de publicar

- El log de arranque dice `Adjuntos en Cloudflare R2 (bucket …)` y ya no avisa de `libgssapi`.
- **IP real:** entrar desde dos redes distintas. En SEG-06, los ingresos deben mostrar IP públicas distintas y ninguna `10.x`. Si siguen saliendo `10.x`, el encabezado `CF-Connecting-IP` no llega y hay que revisar `IpCliente`.
- CORS: el frontend publicado funciona; `localhost` ya no está permitido en Render.

## 6. Logs

- La API registra solo el tipo de error, el método y la ruta, nunca datos ni parámetros.
- PostgreSQL registra las sentencias de más de 2 s **con sus parámetros** (`log_min_duration_statement = 2000`, `log_parameter_max_length = -1`), que podrían llevar texto clínico. Solo lo cambia un superusuario: pedir a soporte de Render `log_parameter_max_length = 0`.
