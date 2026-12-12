# Entorno local de pruebas y webhooks (decisiones D27–D32)

Decisiones tomadas el 29 de noviembre de 2026 para probar **el flujo completo en local**:

1. Crear la cuenta.
2. Emitir el QR CoDi.
3. Pagar con la app del banco.
4. Recibir el webhook de Pey.
5. Ver a la persona como pagada en la app.

El hosting de los entornos publicados es Railway (decidido el 6 de diciembre de 2026): ver la [guía de despliegue en Railway](10-despliegue-railway.md).

## D27 · Docker Desktop solo como motor; el contenedor lo enciende Vagrant

- Docker Desktop se abre para que funcione el motor, pero **no se ejecuta ningún contenedor desde su interfaz**.
- Todo pasa por Vagrant con el proveedor Docker, desde la carpeta `michi-pey-backend`:

| Archivo | Responsabilidad |
|---|---|
| `Vagrantfile` | **Solo crea y enciende el contenedor**: nombre, puertos, volúmenes, SSH. No instala nada. |
| `provision/Dockerfile` | **Infraestructura**: Ubuntu 26.04 LTS (la LTS más reciente), servidor SSH, usuarios, carpeta de datos y puertos. |
| `provision/bootstrap.sh` | **Dependencias del proyecto**: .NET 10 SDK, PostgreSQL 18, RabbitMQ, ngrok, paquetes NuGet, base de datos, migraciones y datos iniciales. Se ejecuta a mano después de `vagrant up`. |
| `provision/services.sh` | Arranca y detiene PostgreSQL y RabbitMQ. Los contenedores no tienen systemd, así que el contenedor lo llama al iniciar y al apagarse. |

```powershell
copy provision\michipey.env.example provision\michipey.env
```

```powershell
vagrant up --provider=docker
```

```powershell
vagrant ssh -c "bash /vagrant/provision/bootstrap.sh"
```

**Por qué Ubuntu 26.04:**

- Su repositorio oficial ya trae `dotnet-sdk-10.0`, `postgresql-18` y `rabbitmq-server 4.0`. Solo ngrok viene del repositorio firmado de ngrok, así que hay menos fuentes de terceros que vigilar (OWASP A03, cadena de suministro).
- Se verificó el 29-nov-2026 con la imagen `ubuntu:26.04` (26.04.1 LTS).

**Cuidado con root:**

- `bootstrap.sh` se ejecuta como el usuario `vagrant` y se niega a correr como root.
- Usa `sudo` solo para apt, los archivos de `/etc` y los usuarios de los servicios.
- NuGet, la compilación y la configuración de ngrok se hacen como `vagrant`, así que nunca quedan archivos de root dentro de la carpeta del proyecto.

**Logs:**

- Cada línea lleva fecha, hora y nivel (`STEP`, `INFO`, `OK`, `WARN`, `FAIL`).
- La salida completa de apt y de dotnet se guarda en `michi-pey-backend\.logs\bootstrap-<fecha>.log`.
- Si un paso falla, se muestran las últimas 30 líneas y el nombre del paso.
- Ningún secreto se escribe en pantalla ni en el log.
- El script se puede volver a ejecutar: los pasos que ya terminaron se saltan.

## D28 · Puertos publicados solo en 127.0.0.1

| Windows | Contenedor | Servicio | Variable para cambiarlo |
|---|---|---|---|
| 127.0.0.1:42222 | 22 | SSH de Vagrant (solo con llave, sin contraseñas) | `MICHIPEY_HOST_SSH_PORT` |
| 127.0.0.1:48080 | 8080 | MichiPey.Api | `MICHIPEY_HOST_API_PORT` |
| 127.0.0.1:45432 | 5432 | PostgreSQL 18 | `MICHIPEY_HOST_PG_PORT` |
| 127.0.0.1:45672 | 5672 | RabbitMQ (AMQP) | `MICHIPEY_HOST_AMQP_PORT` |
| 127.0.0.1:45673 | 15672 | Consola de RabbitMQ | `MICHIPEY_HOST_RABBITMQ_UI_PORT` |
| 127.0.0.1:44040 | 4040 | Inspector de ngrok (muestra los webhooks que llegan) | `MICHIPEY_HOST_NGROK_UI_PORT` |

**Por qué estos puertos (cambio del 6-dic-2026):**

- Al principio se usaron los puertos conocidos (2222, 8080, 5433, 5672, 15672 y 4040), pero `vagrant up` falló porque el 5433 ya estaba ocupado.
- Esos puertos los suelen tomar un PostgreSQL de Windows, el contenedor viejo `cocinapatito-dev` u otras herramientas de desarrollo.
- Los nuevos están en el bloque 41000–48999. Casi ningún programa usa esos puertos por defecto.
- Además, el bloque queda debajo del rango dinámico de Windows (49152–65535), donde Hyper-V y WSL reservan puertos.
- Dentro del contenedor los servicios conservan sus puertos estándar: la API, el Worker, ngrok y los scripts no cambian.

**Si aun así un puerto está ocupado en su computadora:**

1. Revisen quién lo usa: `Get-NetTCPConnection -LocalPort 45432 -State Listen`.
2. Si no pueden liberarlo, elijan otro con su variable antes de `vagrant up`, por ejemplo: `$env:MICHIPEY_HOST_PG_PORT = "46432"`.
3. Si el contenedor ya existe, recréenlo con `vagrant destroy -f` y `vagrant up`. La base no se pierde.

- El Worker no abre puertos: solo consume de RabbitMQ y llama a Pey.
- Como todo está atado a `127.0.0.1`, ninguna otra máquina de la red puede conectarse.

**Otras medidas:**

- SSH con `PasswordAuthentication no` y `PermitRootLogin no`. Las llaves de host se generan al arrancar cada contenedor.
- PostgreSQL rechaza al superusuario `postgres` por TCP y solo acepta `scram-sha-256` desde la red de Docker.
- RabbitMQ no tiene el usuario `guest`.
- La API corre con el rol `michipey_app`, que solo puede leer y escribir filas. No puede crear tablas ni modificar o borrar pagos o auditoría; una prueba de integración lo comprueba.

## D29 · Datos de PostgreSQL en `%LOCALAPPDATA%\MichiPey`

| Ruta en Windows | Montada en | Contenido |
|---|---|---|
| `C:\Users\<tu usuario>\AppData\Local\MichiPey\postgres` | `/var/lib/postgresql` | Archivos de datos de PostgreSQL 18 |
| `C:\Users\<tu usuario>\AppData\Local\MichiPey\backups` | `/var/backups/michipey` | Respaldos de `scripts/db-backup.sh` |

El `Vagrantfile` crea las carpetas y obtiene la ruta de la variable `LOCALAPPDATA`. Funciona para ambos desarrolladores sin editar nada.

**Por qué esta carpeta:**

- Es la ubicación estándar de Windows para datos de aplicaciones por usuario. Docker Desktop también guarda ahí su disco.
- Se escribe sin permisos de administrador.
- No es `%TEMP%`, que Windows limpia.
- No es Escritorio ni Documentos, que OneDrive suele sincronizar.

**Detalles:**

- Se probó el 29-nov-2026: PostgreSQL 18 arranca sobre esa carpeta y conserva los datos aunque el contenedor se borre (`vagrant destroy`).
- Cuando se crea un contenedor nuevo, `bootstrap.sh` detecta los datos existentes y los adopta sin borrarlos.
- No editen ni abran esos archivos con el contenedor encendido. Para copiar la base, usen `scripts/db-backup.sh`.

## D30 · Secretos en archivos ignorados por git

| Archivo | Lo crea | Contenido |
|---|---|---|
| `provision/michipey.env` | Cada dev, copiando el `.example` | Contraseñas de la base y de RabbitMQ, API key de Pey, secreto `whsec_` del webhook, authtoken y dominio de ngrok, primer usuario de caja |
| `provision/michipey.keys.env` | `bootstrap.sh` (una vez) | Llave JWT ES256, llave AES-256-GCM de columnas, llave HMAC |

- Ambos archivos están en `.gitignore`.
- El archivo de entorno **se lee como texto, nunca se ejecuta**, así que `$`, comillas y espacios se toman literales.
- Las contraseñas llegan a PostgreSQL por `\getenv` y a RabbitMQ por la entrada estándar: nunca aparecen en la línea de comandos.
- Si se pierde `michipey.keys.env`, las columnas cifradas de la base local ya no se pueden leer. Por eso `bootstrap.sh` se detiene en lugar de generar llaves nuevas sobre datos existentes.

## D31 · Webhooks en local: ngrok (se confirma D25)

**El problema:**

- Pey necesita una **URL pública con HTTPS** para entregar `codi.qr.payment_received`, y solo permite **un webhook por API key**.
- El receptor tiene que verificar la firma Standard Webhooks, guardar el evento en el *inbox* y marcar al pagador en **nuestra** base.
- Esa base vive dentro del contenedor de cada dev.

### Comparación

| Opción | ¿Llega a la base local? | Lenguaje del receptor | Costo | Configuración | Veredicto |
|---|---|---|---|---|---|
| **ngrok** (agente en el contenedor) | Sí, reenvía directo a `MichiPey.Api` | El nuestro (.NET) | Gratis: 1 dominio fijo por cuenta | Authtoken y dominio en `michipey.env`; `scripts/tunnel.sh` | **Elegido** |
| Netlify Functions + `netlify dev --live` | No por sí misma. La función en la nube no ve la base local; `--live` es otro túnel hacia `localhost` | JavaScript, TypeScript o Go (no .NET) | Gratis con límites | Crear un sitio de Netlify, el CLI y una función puente | Descartado para local |
| AWS Lambda (.NET 10, runtime `dotnet10`) | No. Haría falta una cola (SQS) y un consumidor local, o exponer local de todos modos | .NET 10 | Capa gratuita; requiere cuenta de AWS con tarjeta | IAM, Function URL o API Gateway, y SQS | Descartado para local. Descartado también como hosting: se eligió Railway ([guía 10](10-despliegue-railway.md)). |
| webhook.site (gratis) | Solo con `whcli forward`, y la URL gratuita caduca a los 7 días con ~100 peticiones | Ninguno (solo inspección) | Gratis | Nada para inspeccionar | **Solo como inspector puntual** |

**Por qué ngrok:**

- Cumple los dos criterios del equipo: configuración sencilla e integración con el código local, y costo cero con dos devs.
- La lógica del webhook vive en un solo lugar (`POST /webhooks/pey` de `MichiPey.Api`), con las mismas pruebas, la misma verificación de firma y la misma transacción con *outbox* que se usarán al hospedar.
- Al hospedar el backend solo cambia la URL registrada en Pey.

**Netlify y Lambda:**

- Obligarían a escribir y mantener un segundo receptor en otro lenguaje o servicio, y a tender un puente hacia la base local.
- Es decir, más piezas sin resolver el problema de fondo.
- **No hace falta crear el proyecto de Netlify.**

**webhook.site sirve para una cosa:**

- Ver una vez el payload y los encabezados reales que manda Pey (`webhook-id`, `webhook-timestamp`, `webhook-signature`) antes de apuntar Pey a ngrok.
- No la usen con pagos reales de personas: el payload incluye la CLABE del pagador y quedaría guardado en un servicio de terceros (LFPDPPP).
- La URL de webhook.site que tienen guardada sigue siendo suya; el backend no la usa.

### Cómo se prueba el flujo completo

Abran tres terminales con `vagrant ssh`:

| Terminal | Comando | Qué hace |
|---|---|---|
| 1 | `bash /vagrant/scripts/run-api.sh` | API en http://127.0.0.1:48080 (desde Windows) |
| 2 | `bash /vagrant/scripts/run-worker.sh` | Procesa webhooks, vence QRs y concilia |
| 3 | `bash /vagrant/scripts/tunnel.sh` | https://&lt;NGROK_DOMAIN&gt; → API; inspector en http://127.0.0.1:44040 (desde Windows) |

En el portal de Pey (Desarrollador → API key → Webhook), registren `https://<NGROK_DOMAIN>/webhooks/pey` y copien el secreto `whsec_…` a `PEY_WEBHOOK_SECRET`.

Después, el recorrido con la API:

1. `POST /api/auth/login` con `DEV_STAFF_EMAIL` y `DEV_STAFF_PASSWORD`, y guarden el `accessToken`.
2. `POST /api/bills` con `{"title":"Prueba","totalAmount":0.01,"currencyCode":"MXN","splitMethod":"EQUAL","participants":[{}]}`. Con 1 persona el mínimo es $0.01, como recomienda Pey.
3. `POST /api/bills/{id}/participants/{participantId}/qr` devuelve el `qrString`.
4. Dibujen el QR con `qrencode` (ver la guía) o con la app Flutter y páguenlo con la app de su banco.
5. Con `GET /api/bills/{id}/events` (SSE) verán `BILL_SETTLED`. Con varias personas, `PARTICIPANT_PAID` por cada una y `BILL_SETTLED` con la última.

Los comandos exactos y todos los casos están en la [guía de pruebas manuales](09-guia-pruebas-manuales.md).

Si el webhook no llega, el Worker consulta a Pey cada 60 s mientras el QR está activo y hasta 5 min después de vencer, y registra el pago por conciliación. Hace lo mismo con los QR reemplazados o cancelados, porque Pey no puede anular un código y alguien todavía podría pagarlo.

## D32 · Pruebas

- `bash /vagrant/scripts/test.sh` ejecuta las pruebas unitarias y de integración. Las de integración usan la base `michipey_test`, que crea `bootstrap.sh`.
- Las pruebas se ejecutan **dentro del contenedor**. En Windows, Smart App Control bloquea los ejecutables de prueba recién compilados, y desactivarlo no es recomendable.
- En Windows, Smart App Control también puede bloquear el generador de código de Wolverine (`JasperFx.SourceGenerator.dll`, error CS8034) al compilar. Si pasa, compilen dentro del contenedor: `bash /vagrant/scripts/test.sh` o `run-api.sh` ya lo hacen.

## Fuentes consultadas (29-nov-2026)

- [Netlify CLI · `netlify dev --live`](https://cli.netlify.com/commands/dev/) y el [foro de Netlify sobre funciones con `--live`](https://answers.netlify.com/t/accessing-functions-via-netlify-dev-with-live-flag/14498)
- [AWS Lambda agrega .NET 10](https://aws.amazon.com/about-aws/whats-new/2026/01/aws-lambda-dot-net-10/) y los [runtimes de Lambda](https://docs.aws.amazon.com/lambda/latest/dg/lambda-runtimes)
- [Límites de webhook.site](https://docs.webhook.site/faq.html) y su [CLI `whcli forward`](https://docs.webhook.site/cli.html)
- [Especificación Standard Webhooks](https://www.standardwebhooks.com) (firma que usa Pey)
