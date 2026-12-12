# Producción: procedimientos

> Pasos para el usuario y el agente en la Fase 10 (`docs/plan.md`). Las contraseñas nunca van en el chat, en Git ni en
> este archivo: las crea y las guarda el usuario.

## 1. Rotación de credenciales (parte C)

**Idea:** crear lo nuevo, probarlo, cambiar y solo al final revocar lo viejo. Una cosa a la vez y fuera del horario de
atención. El orden A → B → C importa:

- **Primero la API pasa a su propio rol** (A) y después se rota la credencial principal (B). Así B ya no toca a la API.
  Además, hoy la credencial principal actual es la que puede ponerle contraseña a `consultorio_api` (comprobado el 2026-12-12); con la nueva
  hay que comprobarlo.
- **`/health` comprueba la base y R2 al arrancar** (`Infrastructure/Salud.cs`): una versión con una conexión mal configurada no
  pasa y Render deja atendiendo a la anterior. **Vale solo si esa versión ya está publicada:** publicarla antes de rotar. En R2 comprueba la
  lectura, no la escritura. Igual se prueba cada credencial antes y se entra a la aplicación después de cada despliegue.

Las contraseñas las genera y guarda el usuario en un gestor: largas, **solo letras y números**.

### Antes de empezar

1. Respaldo de la base (Dashboard → base → Recovery) y, en Render, confirmar que el servicio de la API está en verde.
2. Guardar en el gestor los valores actuales de `DATABASE_URL` y de las cuatro `Almacen__R2__*`: son la vuelta atrás.
3. Publicar antes lo que esté pendiente en `main`. No publicar nada durante la rotación.

### A. La API pasa a `consultorio_api`

1. Usuario, con un cliente de SQL y la credencial principal **actual**, en `clinica_kw1m`:
   `ALTER ROLE consultorio_api LOGIN PASSWORD '<contraseña>';` (y borrar el historial del cliente).
2. Probarla: abrir otra conexión con la URL **externa**, cambiando usuario y contraseña por los de `consultorio_api`, y
   ejecutar `SELECT current_user, cfg.fn_ahora();`. Debe responder `consultorio_api` y la hora de Honduras. Si falla, parar
   aquí: nada ha cambiado.
3. Render → servicio de la API → Environment → `DATABASE_URL`: la URL **interna** con ese usuario y esa contraseña, y la
   base `clinica_kw1m`. Guardar con **Save and deploy** (reutiliza la versión ya compilada). La instancia anterior atiende
   hasta que la nueva está lista.
4. En cuanto quede en verde: entrar, abrir la agenda y registrar un paciente de prueba.
5. El agente comprueba con el MCP que hay conexiones de `consultorio_api` (la API abre la primera al entrar alguien).
6. `conexion.local.json`, `ConnectionStrings:Consultorio`: la misma cuenta con la URL externa, para que la API local tenga
   los mismos permisos que la publicada.

**Vuelta atrás:** poner el valor guardado de `DATABASE_URL` y **Save and deploy**. Sirve hasta el paso B6. Un error 500 nuevo
en una sola pantalla puede ser un permiso que falta: se corrige con una migración.

### B. Credencial principal de la base

Render no cambia la contraseña: crea un usuario nuevo, y el anterior sigue valiendo hasta que se borra.

1. Dashboard → base → Info → Credential Rotation → **New default credential** → Create Credential.
2. `.env` del backend: `DATABASE_URL` con la URL **externa** nueva. Recargar VS Code.
3. El agente comprueba con el MCP, sin mostrar nombres de usuario. Las tres deben dar verdadero:
   ```sql
   SELECT (SELECT bool_and(pg_has_role(current_user, c.relowner, 'MEMBER'))
             FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname IN ('public','seg','cfg','cat','pac','cli','inv','fac','egr','rep')) AS tablas,
          (SELECT bool_and(pg_has_role(current_user, p.proowner, 'MEMBER'))
             FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname IN ('seg','cfg','cat','pac','cli','inv','fac','egr','rep')) AS funciones,
          pg_has_role(current_user, 'consultorio_api', 'MEMBER WITH ADMIN OPTION') AS administra_rol_api;
   ```
   Si alguna da falso, **no borrar la anterior**: sin eso no se podrían aplicar migraciones o cambiar la contraseña de la API.
   Si solo falla la tercera, con la credencial anterior: `GRANT consultorio_api TO <usuario nuevo> WITH ADMIN OPTION;`.
   Si fallan las otras, pedir ayuda a soporte de Render.
4. Cerrar los clientes de SQL y cualquier API local que use la anterior. Actualizar cualquier otra herramienta que la tenga.
5. El agente comprueba que nadie la usa. Debe dar 0 en dos consultas separadas por unos minutos:
   ```sql
   SELECT count(*) FROM pg_stat_activity
    WHERE datname = current_database() AND usename NOT IN (current_user, 'consultorio_api');
   ```
6. Dashboard → base → Info → borrar la credencial **anterior**. **No tiene vuelta atrás.** Si es el usuario original de la
   base, Render no lo elimina: le quita el ingreso y conserva sus objetos.
7. Comprobar: la aplicación sigue funcionando; un cliente de SQL con la credencial vieja ya **no** entra; el agente repite B3.

La credencial nueva queda solo para el MCP (migraciones). La que está en el historial de `main` deja de servir, así que no hace
falta reescribir el historial.

### C. Token de R2

No usar **Roll** sobre el token actual: la documentación consultada no aclara si el secreto viejo deja de servir al instante.

1. Con el token actual, subir en un paciente de prueba un PDF inventado y abrirlo.
2. Cloudflare → R2 → Account Details → API Tokens → **Manage** → **Create Account API token**. Permiso **Object Read & Write**,
   **solo** para el bucket `consultorio-adjuntos`, sin vencimiento. (Uno de usuario dejaría de servir si esa persona sale de la cuenta.)
3. Guardar el Access Key ID y el Secret Access Key en el gestor: el secreto se muestra **una sola vez**.
4. Render → Environment: cambiar **juntas** `Almacen__R2__AccessKeyId` y `Almacen__R2__SecretAccessKey`. `CuentaId` y `Bucket`
   no cambian. **Save and deploy**.
5. En verde, `/health` ya comprobó que el token lee. Falta la escritura: en la aplicación, abrir el PDF del paso 1
   (lectura), subir otro (escritura), descargarlo y anularlo.
6. Cambiar los mismos dos valores en `conexion.local.json`.
7. Cloudflare → API Tokens: borrar el token **anterior**.
8. Repetir el paso 5: confirma que la API usa el nuevo.

**Vuelta atrás (hasta el paso 7):** poner los dos valores guardados y **Save and deploy**. Mientras tanto solo fallarían los
adjuntos; el resto del sistema sigue.

### Al terminar

Borrar del gestor los valores viejos y anotar en `progreso.md` la fecha, sin ningún valor.

Fuentes: [credenciales de Render](https://render.com/docs/postgresql-credentials),
[variables de entorno de Render](https://render.com/docs/configure-environment-variables),
[despliegues de Render](https://render.com/docs/deploys), [tokens de R2](https://developers.cloudflare.com/r2/api/tokens/).

## 2. Usuario de la API con permisos mínimos

V054 creó el rol `consultorio_api` con sus permisos, pero sin ingreso ni contraseña. Se activa en la sección 1, parte A. Para
cambiarle la contraseña después: otra vez `ALTER ROLE`, y enseguida `DATABASE_URL` en Render. Entre una cosa y la otra las conexiones
nuevas fallan, así que va fuera del horario de atención.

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
entrara en recuperación, y eso corta también a producción. Las pruebas van con 4 en paralelo y las
corridas completas, **siempre fuera del horario de atención**.

**Candado:** las pruebas leen solo `ConnectionStrings:Pruebas` y se omiten si la base es `clinica_kw1m` o no termina en
`_pruebas` (`CandadoPruebas`). Los dos MCP rechazan la base del otro (`mcp/destino.mjs`).

Una migración nueva se aplica y se prueba primero en `consultorio_pruebas`, y después en `clinica_kw1m`.

## 4. Migraciones y despliegue

- El despliegue no ejecuta migraciones. Las que agregan objetos se aplican **antes** de publicar; las que quitan, **después**, cuando la API publicada ya no los usa.
- `render.yaml` no fija el plan (Render conserva el del Dashboard) y usa `/health` como comprobación de salud.
- **`/health`** responde 503 hasta que la base (`cfg.fn_ahora()`) y R2 (leer una clave que no existe) contestan bien una vez; después responde 200 sin volver a consultarlos, para que una falla pasajera de R2 no saque de servicio al sistema. Si un despliegue no pasa, el log dice cuál falló (`La API no está lista: falla …`), sin datos de la conexión. **Costo:** si la API se reinicia justo durante una caída de R2, no atiende hasta que R2 vuelva.

## 5. Comprobaciones en Render después de publicar

- El log de arranque dice `Adjuntos en Cloudflare R2 (bucket …)` y ya no avisa de `libgssapi`.
- **IP real:** entrar desde dos redes distintas. En SEG-06, los ingresos deben mostrar IP públicas distintas y ninguna `10.x`. Si siguen saliendo `10.x`, el encabezado `CF-Connecting-IP` no llega y hay que revisar `IpCliente`.
- CORS: el frontend publicado funciona; `localhost` ya no está permitido en Render.

## 6. Logs

- La API registra solo el tipo de error, el método y la ruta, nunca datos ni parámetros.
- PostgreSQL registra las sentencias de más de 2 s **con sus parámetros** (`log_min_duration_statement = 2000`, `log_parameter_max_length = -1`), que podrían llevar texto clínico. Solo lo cambia un superusuario: pedir a soporte de Render `log_parameter_max_length = 0`.
