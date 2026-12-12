# MichiPey · backend

API, Worker y base de datos que dividen una cuenta entre 1 y 20 personas y cobran a cada una con su
propio QR CoDi a través de la API de Pey.

Stack: .NET 10, PostgreSQL 18 (Dapper), Wolverine con RabbitMQ y SSE.

## Arranque local (primera vez)

1. Abran Docker Desktop. No hace falta encender ningún contenedor desde ahí.
2. Desde esta carpeta (`michi-pey-backend`) copien la plantilla de configuración y llénenla. Las instrucciones vienen en el mismo archivo.

```powershell
copy provision\michipey.env.example provision\michipey.env
```

3. Creen y enciendan el contenedor. Este paso solo crea el contenedor; no instala nada.

```powershell
vagrant up --provider=docker
```

4. Instalen y configuren las dependencias: .NET 10, PostgreSQL 18, RabbitMQ, ngrok, NuGet, la base y las migraciones.

```powershell
vagrant ssh -c "bash /vagrant/provision/bootstrap.sh"
```

Después, dentro de `vagrant ssh`:

| Comando | Qué hace |
|---|---|
| `bash /vagrant/scripts/run-api.sh` | API; desde Windows en http://127.0.0.1:48080 (`/health/ready`) |
| `bash /vagrant/scripts/run-worker.sh` | Webhooks, vencimiento de QRs y conciliación |
| `bash /vagrant/scripts/tunnel.sh` | URL pública de ngrok para los webhooks de Pey |
| `bash /vagrant/scripts/test.sh` | Pruebas unitarias y de integración |
| `bash /vagrant/scripts/reset-staff-password.sh` | Pone una contraseña nueva a un usuario y cierra sus sesiones (la app no tiene "Olvidé mi contraseña") |
| `bash /vagrant/scripts/db-backup.sh` | Respaldo de la base en `%LOCALAPPDATA%\MichiPey\backups` |
| `sudo michipey-services status` | Estado de PostgreSQL y RabbitMQ |

- Puertos en Windows: API 48080, PostgreSQL 45432, RabbitMQ 45672 y consola 45673, ngrok 44040, SSH 42222.
  Se pueden cambiar con variables `MICHIPEY_HOST_*` (ver [docs/08](docs/08-entorno-local-y-webhooks.md)).
- Los datos de PostgreSQL viven en `C:\Users\<usuario>\AppData\Local\MichiPey\postgres` y sobreviven a `vagrant destroy`.
- Cada ejecución de bootstrap deja su log en `.logs\`.

## Estructura

```
Vagrantfile                 crea el contenedor (sin instalar nada)
provision/                  Dockerfile (infraestructura), bootstrap.sh (dependencias), plantilla .env
scripts/                    ejecutar API, Worker, túnel, pruebas y respaldo
db/migrations/              SQL versionado (DbUp), sin SQL dinámico
src/MichiPey.Domain         reglas de negocio puras (reparto, mínimos, QR, pagos)
src/MichiPey.Application    casos de uso y puertos (hexagonal)
src/MichiPey.Infrastructure Dapper, Pey, cifrado, Wolverine/RabbitMQ
src/MichiPey.Api            endpoints, JWT, webhook de Pey y SSE
src/MichiPey.Worker         procesa webhooks, vence QRs y concilia con Pey
src/MichiPey.Tools          migrate · seed-bank-account · seed-staff · reset-password (rol dueño)
tests/                      xUnit v3 + Shouldly + NSubstitute + WireMock
```

## API

Todas las rutas piden `Authorization: Bearer <accessToken>`, salvo registro, login, refresh, health y el webhook.
Cada usuario solo ve y opera las cuentas que él creó; las de otro responden `404`.

| Método y ruta | Uso |
|---|---|
| `POST /api/auth/register` | Registro abierto del personal (sin tokens; después, login) |
| `POST /api/auth/login` · `refresh` · `logout` | Sesión del personal por teléfono (`X-Device-Id`; JWT ES256, refresh rotativo). 5 contraseñas incorrectas pausan 5 min solo ese teléfono |
| `GET /api/auth/me` · `PATCH /api/auth/me` | Perfil propio: nombre, correo y `termsAccepted` (cambiar el correo pide la contraseña actual) |
| `POST /api/auth/me/terms` | Aceptar términos y aviso de privacidad; sin aceptarlos, lo demás responde `403 TERMS_ACCEPTANCE_REQUIRED` |
| `GET /api/bank-accounts` | Cuentas receptoras |
| `POST /api/bills` | Crear cuenta (`EQUAL` o `CUSTOM`, de 1 a 20 personas) |
| `GET /api/bills?status=OPEN` | Cuentas abiertas del usuario, para retomar un cobro |
| `GET /api/bills/{id}` | Estado, personas y QR activo |
| `POST /api/bills/{id}/participants/{pid}/qr` | Emitir QR. Responde 429 con `Retry-After` si pasaron menos de 15 s. |
| `POST /api/bills/{id}/cancel` | Cancelar (solo sin pagos) |
| `POST /api/bills/{id}/close` | Cerrar con pendientes (solo si ya pagó alguien); queda `CLOSED` |
| `GET /api/bills/{id}/events` | SSE con los cambios de la cuenta |
| `GET /api/payments/alerts` | Pagos que no coinciden (de menos, de más, repetidos o de cobros cerrados o cancelados), últimos 7 días |
| `POST /webhooks/pey` | Webhook de Pey (firma Standard Webhooks) |

**Pruebas manuales paso a paso: [docs/09-guia-pruebas-manuales.md](docs/09-guia-pruebas-manuales.md).**

**Publicar el backend en Railway: [docs/10-despliegue-railway.md](docs/10-despliegue-railway.md).**

**Cómo consume la API el frontend: [docs/11-consumo-api-frontend.md](docs/11-consumo-api-frontend.md).**

Decisiones del entorno y de los webhooks: [docs/08-entorno-local-y-webhooks.md](docs/08-entorno-local-y-webhooks.md).
Diseño completo: [docs/diseno-backend-2026-11-28.pdf](docs/diseno-backend-2026-11-28.pdf).
