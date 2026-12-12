# Despliegue del backend en Railway

Manual paso a paso para publicar el backend de MichiPey en [Railway](https://railway.com) y dejarlo listo para que la
app lo use. Está escrito para quien nunca ha usado Railway: cada paso dice dónde hacer clic, qué escribir y qué
deben ver.

**Parte de cero:** supone que no existe cuenta, proyecto, base de datos ni variables en Railway. Sigan las partes 0 a
11 en orden, sin saltarse ninguna. La parte 12 es para después, cuando ya esté funcionando.

Fecha: 6 de diciembre de 2026; revisado para una instalación desde cero el 12 de diciembre de 2026. Las pantallas de Railway cambian con el tiempo. Si un botón tiene otro nombre, busquen
la misma función en la misma pantalla; los nombres de este manual salen de la documentación oficial de Railway
(docs.railway.com) a esta fecha.

## Contenido

| Parte | Qué hacen | Tiempo aproximado |
|---|---|---|
| [0](#0-antes-de-empezar) | Revisar lo que necesitan | 10 min |
| [1](#1-conceptos-de-railway-que-usa-este-manual) | Conceptos de Railway | 5 min de lectura |
| [2](#2-cuenta-y-plan) | Cuenta y plan | 10 min |
| [3](#3-proyecto) | Crear el proyecto | 2 min |
| [4](#4-generar-las-variables-en-su-computadora) | Generar secretos y variables | 5 min |
| [5](#5-servicio-postgres) | PostgreSQL | 5 min |
| [6](#6-servicio-rabbitmq) | RabbitMQ | 10 min |
| [7](#7-preparar-la-base-de-datos) | Preparar la base | 10 min |
| [8](#8-servicio-api) | La API | 15 min |
| [9](#9-servicio-worker) | El Worker | 10 min |
| [10](#10-conectar-pey) | Conectar el webhook de Pey | 10 min |
| [11](#11-verificar-todo) | Verificar con Postman y un pago real | 15 min |
| [12](#12-operación-del-día-a-día) | Día a día: despliegues, logs, migraciones | — |
| [13](#13-problemas-comunes) | Problemas comunes | — |
| [14](#14-qué-se-agregó-al-backend-para-railway) | Qué se agregó al código y cómo se probó | — |

## Qué van a tener al terminar

Un proyecto de Railway con **cuatro servicios** que se hablan por la red privada de Railway:

| Servicio | Qué es | ¿Tiene URL pública? |
|---|---|---|
| `Postgres` | PostgreSQL 18 administrado por Railway, con volumen | No (solo durante la parte 7, y luego se quita) |
| `rabbitmq` | RabbitMQ 4.4 (imagen oficial de Docker), con volumen | No |
| `api` | `MichiPey.Api`, construida desde GitHub con el `Dockerfile` del backend | **Sí**: `https://<algo>.up.railway.app` |
| `worker` | `MichiPey.Worker`, misma imagen que la API | No |

```text
App Android ──HTTPS──► api ──┬──► Postgres   (red privada de Railway)
Pey (webhook) ──HTTPS──► api ├──► rabbitmq ◄── worker ──► Postgres
                             └──► Pey (api.pey.mx)         worker ──► Pey
```

La app y Pey solo ven la URL pública de la `api`. La base de datos y RabbitMQ nunca quedan expuestos a Internet,
salvo la base durante unos minutos en la parte 7.

---

## 0. Antes de empezar

Revisen cada punto. Si falta uno, resuélvanlo antes de seguir.

**Orden y por qué importa:**

| Orden | Qué | Si se hace en otro orden |
|---|---|---|
| 1 | Código completo en `main` (0.2) | Railway no encuentra el `Dockerfile`, o publica una versión que no coincide con la base |
| 2 | Secretos y variables (parte 4) | No hay qué pegar en los servicios |
| 3 | `Postgres` y `rabbitmq` (partes 5 y 6) | La API no arranca |
| 4 | Base preparada (parte 7) | La API arranca, pero no hay tablas ni usuarios |
| 5 | `api` y luego `worker` (partes 8 y 9) | — |
| 6 | Webhook de Pey (parte 10) | Necesita el dominio de la `api` |

| # | Requisito | Cómo comprobarlo |
|---|---|---|
| 0.1 | El entorno local funciona: `vagrant up` y el `bootstrap.sh` terminaron sin errores. Si nunca lo han instalado, empiecen por la [guía 09, parte A1](09-guia-pruebas-manuales.md#a1-primera-vez) | `vagrant ssh -c "bash /vagrant/scripts/test.sh"` pasa. Los scripts de este manual corren dentro de ese contenedor |
| 0.2 | El código con los archivos de Railway está en GitHub, en la rama que van a desplegar (en este manual: `main`) | En GitHub, **con la rama `main` seleccionada**, dentro de `michi-pey-backend/` existen `Dockerfile`, `.dockerignore`, `deploy/start.sh`, `scripts/railway/` y, en `db/migrations/`, los archivos `0001` a `0004` |
| 0.2b | Su computadora tiene **ese mismo código** (la misma rama, actualizada y sin cambios a medias) | Los scripts de las partes 4 y 7 corren desde su copia local: crean la base con las migraciones que tengan ahí. Si la copia y `main` no coinciden, la API y la base tampoco |
| 0.3 | Una cuenta de GitHub con acceso al repositorio `RazFernandez/CocinaPatito` | Pueden abrir el repositorio en GitHub con su sesión |
| 0.4 | El dueño del repositorio (`RazFernandez`) puede autorizar la app de Railway en ese repositorio | Lo necesitarán en la parte 8.2. Solo el dueño puede instalar apps de GitHub en su repositorio |
| 0.5 | Acceso al portal de Pey ([portal.mipey.mx](https://portal.mipey.mx) → Desarrollador) | Ven sus API keys y el `bankAccountId` de la cuenta que recibe |
| 0.6 | Una **API key de Pey distinta** a la que usan con ngrok | Pey acepta **una sola URL de webhook por API key**. Si usan la misma key, el webhook dejará de llegar a ngrok o a Railway. Si el portal no deja crear otra key, usen la de un integrante que no vaya a usar ngrok |
| 0.7 | Una tarjeta de crédito o débito para el plan Hobby (parte 2) | — |

Antes de subir, revisen con `git status` que no queden archivos nuevos sin agregar (por ejemplo, migraciones): Railway
solo ve lo que está en GitHub. Al subirlos, marquen los scripts como ejecutables (el `git` lo hacen ustedes, desde la
carpeta del repositorio, `CocinaPatito`):

```powershell
git add --chmod=+x michi-pey-backend/deploy/start.sh
git add --chmod=+x michi-pey-backend/scripts/railway/prepare.sh
git add --chmod=+x michi-pey-backend/scripts/railway/db-setup.sh
git add --chmod=+x michi-pey-backend/scripts/reset-staff-password.sh
```

El `Dockerfile` también da permiso de ejecución a `start.sh`, así que la imagen funciona aunque olviden ese paso.

---

## 1. Conceptos de Railway que usa este manual

| Término | Qué es |
|---|---|
| **Proyecto** (*project*) | Contenedor de todo: aquí viven los cuatro servicios. Se ve como un lienzo (*canvas*) con una tarjeta por servicio |
| **Servicio** (*service*) | Un programa que corre: una base de datos, una imagen de Docker o código de GitHub. Cada uno tiene sus pestañas **Deployments**, **Variables**, **Metrics** y **Settings** |
| **Variables** | Variables de entorno del servicio. El backend lee toda su configuración de ahí |
| **Raw Editor** | Botón de la pestaña **Variables** para pegar muchas variables a la vez, en formato `CLAVE=valor`, una por línea |
| **Referencia** `${{Servicio.VARIABLE}}` | Railway la reemplaza por el valor de la variable de otro servicio. Ejemplo: `${{Postgres.RAILWAY_PRIVATE_DOMAIN}}` se vuelve el nombre interno del servicio `Postgres` |
| **Cambios en espera** (*staged changes*) | Al crear servicios o cambiar variables y ajustes, Railway **no los aplica solo**: los junta y muestra un botón **Deploy** arriba del lienzo. Hasta que hacen clic ahí, nada cambia |
| **Deployment** | Cada versión que se construye y arranca. En la pestaña **Deployments** ven el estado y los logs de construcción (*Build Logs*) y de ejecución (*Deploy Logs*) |
| **Volume** | Disco que sobrevive a los redespliegues. Sin volumen, todo lo que el servicio escribe se pierde al redesplegar |
| **Red privada** | Los servicios del mismo proyecto se hablan por `<servicio>.railway.internal`, cifrado por Railway. No sale a Internet |
| **Dominio público** | `https://<algo>.up.railway.app`, con HTTPS automático. Solo la `api` tendrá uno |
| **Public Access / TCP Proxy** | Expone un puerto TCP a Internet (por ejemplo, PostgreSQL). Solo lo usarán unos minutos en la parte 7 |

---

## 2. Cuenta y plan

1. Abran [railway.com](https://railway.com) y entren con **Login** → **GitHub**. Así su cuenta de Railway queda ligada a
   GitHub, lo cual es obligatorio para desplegar desde un repositorio.
2. Railway verifica las cuentas nuevas de forma automática. Mientras la cuenta no esté verificada es un *Limited Trial*:
   tiene **salida a Internet restringida**, y la API no podría llamar a Pey. Si ven un aviso de verificación, sigan
   [railway.com/verify](https://railway.com/verify). Railway no atiende solicitudes manuales; si no los verifica, pasar
   al plan Hobby quita la restricción.
3. Elijan el plan. Este backend necesita **4 servicios encendidos todo el tiempo**:

| Plan | Precio | ¿Sirve para MichiPey? |
|---|---|---|
| Free | $0 | **No.** Máximo 3 servicios y se duermen tras 5 a 10 minutos sin tráfico: el webhook de Pey no llegaría |
| Trial | $5 de crédito una sola vez, 30 días, sin tarjeta | **Solo para probar unos días.** Permite hasta 5 servicios y no se duermen, pero RAM y vCPU son limitados y, al acabarse el crédito o los 30 días, los servicios se detienen |
| Hobby | **$5 USD al mes, incluye $5 de consumo** | **Sí, el recomendado.** Lo que pase de $5 de consumo se cobra aparte |
| Pro | $20 USD al mes, incluye $20 de consumo | Para producción con más carga |

   Para cambiar de plan, abran el menú de su cuenta (su foto, arriba a la derecha) y busquen la sección de planes o
   facturación (*Plans* / *Billing*).

4. **Costo estimado:** en el ensayo local los cuatro servicios usaron juntos unos 360 MB de memoria en reposo y hasta
   700 MB con muchos inicios de sesión seguidos. A $10 USD por GB al mes son unos $4 a $7 de memoria, más CPU y disco:
   calculen **entre $5 y $10 USD al mes**. El consumo real lo ven en la página **Usage** de su cuenta; revísenla el
   primer día.

---

## 3. Proyecto

1. En el panel de Railway hagan clic en **New Project** → **Empty project**.
2. Abran **Settings** del proyecto y cámbienle el nombre a `michipey-staging`.
3. **Región:** los cuatro servicios deben estar en la **misma región**. Cuando la parte 5 y siguientes lo indiquen, en
   **Settings** de cada servicio → sección **Scale** → campo **Regions**, elijan la misma, por ejemplo
   **US East Metal (Virginia)**. Las regiones disponibles son US West (California), US East (Virginia),
   EU West (Ámsterdam) y Southeast Asia (Singapur); para México convienen las de Estados Unidos.

---

## 4. Generar las variables en su computadora

Railway necesita contraseñas y llaves **nuevas**, distintas de las de su entorno local. Un script las genera dentro del
contenedor de desarrollo y prepara un archivo por servicio, listo para pegar.

### 4.1 Llenar `provision/railway.env`

En PowerShell, desde `michi-pey-backend`:

```powershell
copy provision\railway.env.example provision\railway.env
notepad provision\railway.env
```

| Variable | Qué poner | Obligatoria |
|---|---|---|
| `RAILWAY_POSTGRES_SERVICE` | Nombre exacto del servicio de PostgreSQL en Railway. Déjenlo en `Postgres` | Sí |
| `RAILWAY_RABBITMQ_SERVICE` | Nombre exacto del servicio de RabbitMQ. Déjenlo en `rabbitmq` | Sí |
| `PEY_API_KEY` | La API key de Pey para Railway (requisito 0.6) | Sí, para emitir QR |
| `PEY_WEBHOOK_SECRET` | Déjenla **vacía** por ahora. La llenan en la parte 10 | No, todavía |
| `PEY_BANK_ACCOUNT_ID` | `bankAccountId` (ULID) de la cuenta que recibe, con CoDi activo | Sí |
| `PEY_BANK_ACCOUNT_ALIAS` | Nombre visible de esa cuenta | No |
| `STAFF_EMAIL`, `STAFF_DISPLAY_NAME`, `STAFF_PASSWORD` | Usuario con el que iniciarán sesión en Railway. Contraseña de 12 a 128 caracteres, distinta a la local. Si dejan vacío el nombre visible, se usa lo que va antes de la `@` del correo | Sí |
| `CORS_ALLOWED_ORIGINS` | Solo si alguien usará la app en **navegador** (Flutter web): su origen exacto, por ejemplo `https://michipey-web.example.com`. Para Android déjenla vacía | No |

`provision/railway.env` está en `.gitignore`. No lo suban ni compartan sus valores.

### 4.2 Ejecutar el script

```powershell
vagrant ssh -c "bash /vagrant/scripts/railway/prepare.sh"
```

Esperado: un aviso `[WARN] PEY_WEBHOOK_SECRET is empty` (normal la primera vez; se llena en la parte 10). Si sale otro
`[WARN]`, falta un dato en `railway.env`: llénenlo y repitan. Termina con `[STEP] Done` y crea estos archivos, todos dentro de `provision\railway\` (ignorada por git):

| Archivo | Qué contiene | Uso |
|---|---|---|
| `secrets.env` | Contraseñas de la base y de RabbitMQ, llave JWT, llave de cifrado y llave de hash del ambiente Railway | **Guárdenlo.** Se crea una sola vez; si lo borran después de tener datos, la información cifrada ya no se puede leer |
| `variables-rabbitmq.env` | Variables del servicio `rabbitmq` | Parte 6 |
| `variables-api.env` | Variables del servicio `api` | Parte 8 |
| `variables-worker.env` | Variables del servicio `worker` | Parte 9 |

Pueden ejecutar el script otra vez cuando cambien `provision/railway.env`: regenera los tres archivos de variables y
**conserva** `secrets.env`.

> Guarden una copia de `provision\railway\secrets.env` en un lugar seguro del equipo (por ejemplo, un gestor de
> contraseñas). Es la única copia de las llaves del ambiente Railway.

---

## 5. Servicio Postgres

1. Dentro del proyecto, hagan clic en **New** (arriba a la derecha del lienzo; también funciona `Ctrl+K` y escribir
   *new service*) → **Database** → **PostgreSQL**. Si no ven *Database*, escriban `PostgreSQL` en el buscador del mismo
   menú.
2. Aparece una tarjeta llamada **Postgres**. Comprueben que el nombre sea exactamente `Postgres`. Si es otro, pongan ese
   nombre en `RAILWAY_POSTGRES_SERVICE` de `provision/railway.env` y repitan la parte 4.2.
3. Abran la tarjeta → **Settings** y revisen la imagen en la sección de origen (*Source*): debe ser
   `ghcr.io/railwayapp-templates/postgres-ssl:18`. **El `:18` es obligatorio**: el esquema usa `uuidv7()`, que solo existe
   en PostgreSQL 18. El script de la parte 7 también lo verifica. Si sale otra versión, como la base está vacía, lo más
   simple es borrar el servicio y su volumen y crearlo otra vez; si Railway sigue creando una versión anterior, actualícenla en la
   pestaña **Database** → **Config** → **Major Version Upgrade** → 18.
4. En **Settings** → **Scale** → **Regions**, elijan la región del proyecto (parte 3).
5. Si arriba del lienzo aparece **Deploy**, hagan clic. Esperen a que la tarjeta diga que está activa (*Active* /
   *Online*).

No cambien la imagen, el comando ni las variables de este servicio: Railway lo administra y ya trae su volumen.

---

## 6. Servicio rabbitmq

Usarán la **imagen oficial** `rabbitmq:4.4-management`. Railway tiene una plantilla de RabbitMQ hecha por la comunidad,
pero no documenta sus variables; con la imagen oficial saben exactamente qué se configura.

**Importante:** RabbitMQ crea su usuario y su *vhost* **solo la primera vez que arranca con el volumen vacío**. Por eso
el orden es: crear el servicio, poner variables y volumen, y **después** desplegar.

1. **New** → **Docker Image**. En *Image name* escriban exactamente:

   ```text
   rabbitmq:4.4-management
   ```

   y presionen `Enter`. **Todavía no hagan clic en Deploy.**
2. Abran la tarjeta nueva → **Settings** → en el nombre del servicio (arriba) escriban `rabbitmq`, en minúsculas.
3. **Settings** → **Scale** → **Regions**: la misma región del proyecto.
4. **Variables** → **Raw Editor**. Abran `provision\railway\variables-rabbitmq.env` en el Bloc de notas, copien **todo**
   el contenido, péguenlo en el Raw Editor y guarden (*Update Variables*). Deben quedar 4 variables:

   | Variable | Para qué |
   |---|---|
   | `RABBITMQ_DEFAULT_USER` | Usuario `michipey_app` |
   | `RABBITMQ_DEFAULT_PASS` | Su contraseña (generada en la parte 4) |
   | `RABBITMQ_DEFAULT_VHOST` | *Vhost* `michipey` |
   | `RABBITMQ_NODENAME` | `rabbit@localhost`: fija el nombre del nodo para que encuentre sus datos aunque Railway cambie el nombre del contenedor en cada despliegue |

5. **Volumen:** hagan clic derecho sobre la tarjeta `rabbitmq` (o `Ctrl+K` y escriban *volume*) → crear volumen
   (*Create Volume* / *Attach Volume*) → elijan el servicio `rabbitmq` → en *Mount path* escriban:

   ```text
   /var/lib/rabbitmq
   ```

6. **No** generen dominio público ni TCP Proxy para este servicio.
7. Hagan clic en **Deploy** (arriba del lienzo).
8. Revisen **Deployments** → el deployment más reciente → **Deploy Logs**. Deben aparecer:

   ```text
   started TCP listener on [::]:5672
   Server startup complete
   ```

Si desplegaron **antes** de poner las variables y el volumen: borren el volumen y el servicio (Settings → al final,
*Delete Service*) y repitan esta parte desde el paso 1.

---

## 7. Preparar la base de datos

Un script crea los roles, la base `michipey`, el esquema (migraciones) y los datos iniciales: la cuenta que recibe y
el usuario del personal. Corre en su contenedor de desarrollo y entra a la base de Railway **por Internet, con TLS**,
así que durante unos minutos habilitarán el acceso público de la base.

### 7.1 Habilitar el acceso público de la base

1. Tarjeta **Postgres** → **Settings** → sección **Networking** → **Public Access** (también se llama *TCP Proxy*).
2. Si pide un puerto, escriban `5432`.
3. Si aparece **Deploy** arriba del lienzo, hagan clic.

Railway crea una dirección como `xxxx.proxy.rlwy.net:12345` y la variable `DATABASE_PUBLIC_URL`.

### 7.2 Copiar `DATABASE_PUBLIC_URL`

Tarjeta **Postgres** → **Variables** → fila `DATABASE_PUBLIC_URL` → botón de copiar (o el ojo para mostrarla y
copiarla). Tiene esta forma:

```text
postgresql://postgres:<contraseña>@<algo>.proxy.rlwy.net:<puerto>/railway
```

No la peguen en chats ni documentos: incluye la contraseña de superusuario.

### 7.3 Ejecutar el script

Desde PowerShell, en `michi-pey-backend`:

```powershell
vagrant ssh
```

Ya dentro del contenedor:

```bash
bash /vagrant/scripts/railway/db-setup.sh
```

Les pedirá la URL: péguenla (no se ve mientras la pegan; es normal) y presionen `Enter`.

### 7.4 Qué deben ver

```text
[STEP] 1/5 Server checks (...proxy.rlwy.net:...)
[ OK ] PostgreSQL 18.x ..., superuser postgres, TLS on
[STEP] 2/5 Roles michipey_owner and michipey_app
[ OK ] roles ready; passwords from provision/railway/secrets.env
[STEP] 3/5 Database michipey
[ OK ] database michipey ready
[STEP] 4/5 Migrations and Wolverine storage (MichiPey.Tools migrate)
... Migrations applied: 0001_schema.sql, 0002_app_role_privileges.sql,
    0003_sessions_login_failures_terms.sql, 0004_close_bill_payment_alerts.sql
[STEP] 5/5 Seed data
... Default receiving bank account registered ...
... Staff user created (DEV_STAFF_EMAIL)
[STEP] Railway database ready
```

Deben aparecer las **cuatro** migraciones. Si ven menos, su copia local no está actualizada (requisito 0.2b):
actualícenla y vuelvan a ejecutar el script.

Con esto ya quedan creados la cuenta bancaria que recibe y el primer usuario. Ese usuario empieza **sin** aceptar los
términos: los acepta en la app la primera vez que entra, o con la carpeta 1 de Postman (parte 11.1).

El script se puede ejecutar varias veces: lo que ya existe no se duplica (la segunda vez dirá `none (up to date)` y
`Staff user already exists`).

### 7.5 Quitar el acceso público

Tarjeta **Postgres** → **Settings** → **Networking** → eliminen el *TCP Proxy / Public Access* que crearon (aparece
listado con su opción para eliminarlo) → **Deploy** si aparece. Desde aquí, la base solo es accesible por la red privada.

---

## 8. Servicio api

### 8.1 Crear el servicio vacío

1. **New** → **Empty Service**.
2. **Settings** → nombre del servicio: `api`.
3. **Settings** → **Scale** → **Regions**: la misma región.
4. **Settings** → **Scale**: dejen **1 réplica**. La API reparte los avisos en vivo (SSE) desde la memoria de cada
   instancia, y con varias réplicas una app podría no recibir algunos avisos.

### 8.2 Conectar el repositorio

1. **Settings** → **Root Directory** (sección de origen, *Source*) → escriban:

   ```text
   /michi-pey-backend
   ```

   Con eso Railway solo descarga esa carpeta del repositorio, y ahí encuentra el `Dockerfile`.
2. **Settings** → **Service Source** → **Connect Repo** → elijan `RazFernandez/CocinaPatito`.
   - Si el repositorio no aparece, falta autorizar la app de Railway en GitHub: el dueño del repositorio abre
     [github.com/apps/railway-app/installations/new](https://github.com/apps/railway-app/installations/new), elige su
     cuenta y da acceso a `CocinaPatito`. Luego vuelvan a **Connect Repo**.
   - Para que cada `push` despliegue solo, al menos un miembro del proyecto de Railway debe tener su GitHub conectado y
     permiso de colaborador en el repositorio.
3. **Settings** → rama que dispara los despliegues (*trigger branch*): `main`.
4. **Settings** → **Watch Paths** (recomendado): escriban `/michi-pey-backend/**`. Así, los cambios del frontend no
   vuelven a construir el backend.

### 8.3 Variables

**Variables** → **Raw Editor** → peguen **todo** el contenido de `provision\railway\variables-api.env` → guardar.

Las variables que deben quedar (los valores salen del archivo; **no los escriban a mano**):

| Variable | Qué es |
|---|---|
| `MICHIPEY_SERVICE` = `api` | La imagen arranca la API |
| `PORT` = `8080` | Puerto donde escucha la API; Railway lo usa también para el *healthcheck* |
| `MichiPey__Database__*` | Conexión a `Postgres` por la red privada, con el rol `michipey_app` |
| `MichiPey__RabbitMq__*` | Conexión a `rabbitmq` por la red privada |
| `MichiPey__Pey__BaseUrl`, `MichiPey__Pey__ApiKey` | API de Pey |
| `MichiPey__Jwt__SigningKeyPem` | Llave que firma las sesiones |
| `MichiPey__Encryption__*` | Llaves de cifrado y de hash de datos personales |
| `MichiPey__Proxy__ClientIpHeader` = `X-Real-IP`, `MichiPey__Proxy__TrustAnyProxy` = `true` | La IP real del cliente llega en ese encabezado del proxy de Railway; sin esto, los límites por IP (20 logins por minuto, 5 registros, 60 refresh) serían **compartidos por todos los usuarios** |
| `MichiPey__Cors__AllowedOrigins__0` … | Solo si llenaron `CORS_ALLOWED_ORIGINS` |

Revisen en la lista que `MichiPey__Database__Host` muestre el nombre interno de Postgres (algo como
`postgres.railway.internal`) y no el texto `${{Postgres.RAILWAY_PRIVATE_DOMAIN}}` en crudo. Si sale en crudo, el nombre
del servicio de base no es `Postgres` (parte 5, paso 2).

### 8.4 Healthcheck

**Settings** → **Healthcheck Path** → `/health/ready`.

Railway llama a esa ruta **solo al desplegar** y no da de alta la versión nueva hasta recibir `200`. Espera hasta
300 segundos. `/health/ready` responde `Healthy` cuando la API ya se conectó a PostgreSQL.

### 8.5 Dominio público

**Settings** → **Networking** → **Public Networking** → **Generate Domain**. Si pregunta el puerto, elijan o escriban
`8080`. Este cambio se aplica de inmediato, sin pasar por **Deploy**; la dirección no responderá hasta terminar 8.6.

Anoten el dominio, por ejemplo `api-production-1234.up.railway.app`. En el resto del manual lo llamamos
`SU-DOMINIO`.

### 8.6 Desplegar

1. Clic en **Deploy** (arriba del lienzo).
2. **Deployments** → el deployment en curso → **Build Logs**. Deben aparecer `Using detected Dockerfile!` y, al final,
   la publicación de `MichiPey.Api` y `MichiPey.Worker`. La primera construcción tarda varios minutos.
3. **Deploy Logs**: deben aparecer `Now listening on: http://[::]:8080` y que el *healthcheck* pasó.
4. Desde PowerShell:

   ```powershell
   curl.exe -s https://SU-DOMINIO/health/ready
   ```

   Esperado: `Healthy`.

---

## 9. Servicio worker

1. **New** → **Empty Service** → **Settings** → nombre `worker`.
2. **Settings** → **Scale** → **Regions**: la misma región. Réplicas: **1**.
3. **Settings** → **Root Directory**: `/michi-pey-backend`; **Service Source** → **Connect Repo** → el mismo repositorio
   y la misma rama `main`; **Watch Paths**: `/michi-pey-backend/**`.
4. **Variables** → **Raw Editor** → peguen todo `provision\railway\variables-worker.env` → guardar. Lleva
   `MICHIPEY_SERVICE=worker` y solo lo que el Worker necesita: base, RabbitMQ, Pey y llaves de cifrado (no la llave JWT
   ni el secreto del webhook).
5. **No** pongan *Healthcheck Path* (el Worker no tiene HTTP y el despliegue fallaría) ni generen dominio.
6. **Deploy**. En **Deploy Logs** deben aparecer:

   ```text
   QR maintenance every 00:01:00, late-notice window 00:05:00
   Successfully started agent wolverinedb://postgresql/.../michipey/wolverine_worker
   ```

La política de reinicio por defecto de Railway (*On Failure*, hasta 10 reinicios) es adecuada; no la cambien.

---

## 10. Conectar Pey

1. En [portal.mipey.mx](https://portal.mipey.mx) → **Desarrollador**, en el webhook de **la API key de Railway**
   (requisito 0.6), registren:

   ```text
   https://SU-DOMINIO/webhooks/pey
   ```

2. Copien el secreto de firma que muestra Pey (empieza con `whsec_`).
3. En Railway: servicio **api** → **Variables** → **New Variable**:
   - Nombre: `MichiPey__Pey__WebhookSecret`
   - Valor: el `whsec_…` copiado
4. Clic en **Deploy**.
5. Para tenerlo también en su archivo local, pónganlo en `PEY_WEBHOOK_SECRET` de `provision/railway.env`. Si después
   vuelven a ejecutar `prepare.sh`, el archivo `variables-api.env` ya lo incluirá.
6. Comprueben que la ruta del webhook responde y rechaza lo que no viene firmado:

   ```powershell
   curl.exe -s -X POST https://SU-DOMINIO/webhooks/pey -d "{}"
   ```

   Esperado: un JSON con `INVALID_SIGNATURE`.

---

## 11. Verificar todo

### 11.1 Con Postman

1. En Postman → **Environments** → `MichiPey · staging`, columna **Current value**:
   - `baseUrl`: `https://SU-DOMINIO` (sin `/` al final).
   - `staffEmail` y `staffPassword`: los `STAFF_EMAIL` y `STAFF_PASSWORD` de `provision/railway.env`.
2. Seleccionen el entorno `MichiPey · staging` (arriba a la derecha).
3. Ejecuten con el **Runner** las carpetas **1, 2, 3 y 5**. Esperado: **0 fallas**. La carpeta 1 acepta los términos del
   usuario. La carpeta 4 se salta sola, porque staging no permite webhooks de prueba.
4. Opcional: las carpetas **7 y 8** prueban el registro, los permisos entre usuarios y la pausa por contraseñas
   incorrectas. Crean usuarios de prueba que se quedan en la base de staging.

### 11.2 Con un pago real de $0.01

1. Ejecuten la carpeta **6** en el mismo entorno. Crea una cuenta de $0.01 y emite un QR real; el `qrString` aparece en
   la consola de Postman (*View* → *Show Postman Console*).
2. Dibujen el QR (guía 09, parte D3) y páguenlo con la opción CoDi de su app bancaria.
3. Vuelvan a ejecutar **Ver la cuenta**: debe decir `SETTLED` y la persona `PAID`.
4. En Railway, **api** → **Deploy Logs**: `Pey webhook … accepted (new: True)`. **worker** → **Deploy Logs**:
   `Webhook … processed (new payment: True, ...)`. Si la revisión cada 60 s del Worker se adelantó al webhook, el pago
   queda igual registrado.

Si los dos pasos salen bien, el backend está listo para que la app lo use. Compartan con el equipo del frontend
`https://SU-DOMINIO` y las credenciales del usuario del personal **por un canal privado**, junto con la
[guía de consumo de la API](11-consumo-api-frontend.md).

---

## 12. Operación del día a día

Esta parte es para **después** de la primera instalación. Si están empezando, no necesitan nada de aquí.

### Desplegar cambios

Cada `push` a `main` que toque `michi-pey-backend/` construye y despliega la `api` y el `worker`. Si un despliegue
falla, Railway mantiene la versión anterior funcionando.

### Ver logs

Servicio → **Deployments** → deployment → **Deploy Logs** (o **Build Logs** si falló la construcción). También desde la
CLI de Railway (`npm i -g @railway/cli`, luego `railway login`, `railway link` y `railway logs`).

### Nueva migración en `db/migrations`

En la primera instalación ya las aplicó la parte 7. Para las que se agreguen después: las migraciones **no** corren
solas al desplegar. Antes de llevar a `main` código que necesita una migración nueva:

1. Parte 7.1: habiliten el acceso público de la base.
2. Parte 7.3: `bash /vagrant/scripts/railway/db-setup.sh`.
3. Parte 7.5: quiten el acceso público.
4. Hagan `push`.

### Alguien olvidó su contraseña

La app no tiene "Olvidé mi contraseña". Quien administra MichiPey pone una nueva:

1. Confirmen que quien la pide es de verdad la persona dueña de la cuenta.
2. Parte 7.1: habiliten el acceso público de la base, y copien la URL (parte 7.2).
3. Dentro de `vagrant ssh`:

   ```bash
   bash /vagrant/scripts/railway/db-setup.sh --reset-password
   ```

   Pide la URL, el correo y la contraseña nueva dos veces (de 12 a 128 caracteres; no se ven al escribir). No toca
   roles, migraciones ni datos iniciales.
4. Esperado: `Password changed (RESET_STAFF_EMAIL); every session of that user was closed`. Si dice
   `No active staff user has that e-mail`, revisen el correo: no cambió nada.
5. Parte 7.5: quiten el acceso público.
6. Den la contraseña nueva en persona o por un canal privado.

### Cambiar una variable

Servicio → **Variables** → editar → **Deploy**. El cambio no aplica hasta ese clic.

### Lo que no deben hacer

- Borrar o regenerar `provision/railway/secrets.env` ni cambiar `MichiPey__Encryption__*` o `HashKey`: los datos ya
  cifrados dejarían de leerse y nadie podría iniciar sesión.
- Cambiar `RABBITMQ_DEFAULT_PASS` en `rabbitmq`: solo aplica en el primer arranque. Si necesitan otra contraseña, borren
  el volumen de `rabbitmq`, repitan la parte 6 y actualicen `MichiPey__RabbitMq__Password` en `api` y `worker`.
- Subir la `api` a más de 1 réplica (parte 8.1).
- Dejar el acceso público de la base encendido.

### Respaldos

En el plan Hobby la base empieza **sin** respaldos programados. Para activarlos: tarjeta **Postgres** → pestaña
**Backups** → elijan la frecuencia (se cobra como espacio de disco). Para la demo son opcionales; para producción,
actívenlos antes de recibir el primer pago real.

### Apagar todo

Proyecto → **Settings** → al final, borrar el proyecto. Se borran los servicios, los volúmenes y los datos.

---

## 13. Problemas comunes

| Síntoma | Causa y solución |
|---|---|
| El build no dice `Using detected Dockerfile!` o falla al detectar el proyecto | La rama elegida no tiene `michi-pey-backend/Dockerfile` (requisito 0.2) o falta el **Root Directory** `/michi-pey-backend` (8.2) |
| La API arranca, pero todo responde 500 y los logs dicen `relation "michipey…" does not exist` o `column … does not exist` | La base no está preparada o tiene menos migraciones que el código: actualicen su copia local (0.2b) y repitan la parte 7 |
| 404 `BANK_ACCOUNT_NOT_FOUND` al crear una cuenta | `PEY_BANK_ACCOUNT_ID` estaba vacío en la parte 4: llénenlo y repitan la parte 7 |
| 403 `TERMS_ACCEPTANCE_REQUIRED` con el primer usuario | Falta aceptar los términos: en la app o con la carpeta 1 de Postman |
| El build falla con `NU1004` o `NU1403` (paquetes) | Los `packages.lock.json` no coinciden con los paquetes. Restauren en el contenedor de desarrollo, suban los lock files y vuelvan a desplegar |
| `MICHIPEY_SERVICE must be 'api' or 'worker'` en Deploy Logs | Falta esa variable en el servicio (parte 8.3 o 9.4) |
| El *healthcheck* falla después de 5 minutos | Revisen Deploy Logs. Lo más común: la base no está preparada (parte 7) o `MichiPey__Database__Password` no coincide con `secrets.env` |
| `password authentication failed for user "michipey_app"` | Pegaron variables de otro `secrets.env`. Vuelvan a ejecutar `db-setup.sh` con el `secrets.env` actual y redespliegen |
| `None of the specified endpoints were reachable` o `ACCESS_REFUSED` (RabbitMQ) | `rabbitmq` arrancó antes de tener variables y volumen: repitan la parte 6 |
| `${{Postgres.RAILWAY_PRIVATE_DOMAIN}}` aparece tal cual en una variable | El servicio de base no se llama `Postgres`: ajusten `RAILWAY_POSTGRES_SERVICE` y repitan las partes 4.2 y 8.3 |
| `db-setup.sh`: `Cannot connect` | El acceso público de la base no está habilitado (7.1) o la URL está incompleta |
| `db-setup.sh`: `MichiPey needs PostgreSQL 18` | La imagen de `Postgres` no termina en `:18` (parte 5, paso 3) |
| 503 `PEY_NOT_CONFIGURED` al emitir un QR | Falta `MichiPey__Pey__ApiKey` en `api` (y en `worker`) |
| Todos los webhooks de Pey dan 401 | Falta `MichiPey__Pey__WebhookSecret` en `api` o es de otra API key (parte 10) |
| Pagaron pero la persona no se marca | Revisen Deploy Logs de `worker`. Si el webhook no llegó, el Worker consulta a Pey cada 60 s y lo encuentra solo |
| 429 en login para todos los usuarios | Faltan `MichiPey__Proxy__ClientIpHeader=X-Real-IP` y `MichiPey__Proxy__TrustAnyProxy=true` en `api` |
| La app deja de recibir avisos en vivo tras 15 minutos | Es el límite de Railway para una conexión HTTP. La app debe reconectarse (guía 11) |
| `Limited Trial` o llamadas a Pey que no salen | La cuenta de Railway no está verificada (parte 2, paso 2) |

---

## 14. Qué se agregó al backend para Railway

| Archivo | Qué hace |
|---|---|
| `Dockerfile` (raíz de `michi-pey-backend`) | Imagen de producción: compila y publica la API y el Worker con versiones de paquetes bloqueadas, corre sin root, sin secretos dentro |
| `.dockerignore` | Deja fuera de la imagen secretos, `provision/`, documentación, pruebas y compilaciones locales |
| `deploy/start.sh` | Arranca la API o el Worker según `MICHIPEY_SERVICE`; la API escucha en `$PORT` |
| `src/MichiPey.Api/Infrastructure/ProxyOptions.cs` | Sección `MichiPey:Proxy`: de qué encabezado sale la IP del cliente y en qué proxy confiar. Por defecto, igual que antes (ngrok local) |
| `src/MichiPey.Api/Infrastructure/ApiCorsOptions.cs` | Sección `MichiPey:Cors`: CORS solo si se listan orígenes. Por defecto, apagado |
| `src/MichiPey.Infrastructure/Options.cs` | `MichiPey:Database:SslMode`; `db-setup.sh` lo usa en `Require` para entrar por Internet |
| `scripts/railway/prepare.sh` | Genera secretos del ambiente y los archivos de variables por servicio |
| `scripts/railway/db-setup.sh` | Roles, base, migraciones y datos iniciales en la base de Railway |
| `provision/railway.env.example` | Plantilla de los datos que ustedes llenan |

**Ensayo desde cero** (12 de diciembre de 2026), en Docker local, sin una cuenta de Railway y en el orden de este manual:

- `prepare.sh` sin secretos previos; `Postgres` (la imagen de Railway) y `rabbitmq` con volúmenes vacíos y el archivo
  de variables generado.
- `db-setup.sh` sobre la base vacía: roles, base, las cuatro migraciones, cuenta bancaria y primer usuario.
- `api` y `worker` con la imagen de producción y sus archivos de variables; los logs esperados de las partes 8 y 9.
- Parte 10: sin secreto, `INVALID_SIGNATURE`; después de agregarlo y volver a arrancar, el webhook firmado se acepta.
- Postman con el entorno staging, carpetas 1, 2, 3, 5, 7 y 8: 52 peticiones, 104 verificaciones, 0 fallas.
- Contraseña olvidada (parte 12): la anterior deja de funcionar y la nueva entra.

**Cómo se probó la primera versión** (6 de diciembre de 2026), sin una cuenta de Railway, reproduciendo sus piezas en Docker local:

- PostgreSQL con **la misma imagen de Railway** (`ghcr.io/railwayapp-templates/postgres-ssl:18`): versión 18.7, TLS
  activo y `postgres` como superusuario.
- RabbitMQ `4.4-management` con un volumen propiedad de root, como los de Railway. El usuario y el *vhost* se crean, y
  los datos se conservan al cambiar el nombre del contenedor.
- `prepare.sh` y `db-setup.sh` completos, dos veces seguidas (la segunda sin duplicar nada).
- La imagen de producción con los archivos de variables generados:
  - login, cuentas y cancelación con aviso SSE a través de RabbitMQ;
  - webhook firmado que llega al Worker;
  - límite de login por IP tomada de `X-Real-IP`;
  - CORS permitido y rechazado.
- La colección de Postman con el entorno staging: 21 peticiones, 39 verificaciones, 0 fallas.

Lo que **no** se pudo probar sin una cuenta: las pantallas de Railway, su proxy real y la entrega real del webhook de
Pey. La parte 11 lo cubre.
