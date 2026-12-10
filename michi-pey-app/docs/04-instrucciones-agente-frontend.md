# Instrucciones para el agente de IA del frontend de MichiPey

**Fecha:** 10 de diciembre de 2026
**Para:** la persona que desarrolla la app Flutter y su agente de IA (Cursor, Claude Code u otro).
**Escrito por:** el lado del backend, porque no hay oportunidad de vernos en persona.

> **Cómo usar este archivo:** dáselo a tu agente como contexto al empezar cada sesión de trabajo (adjúntalo o cópialo
> a las reglas del proyecto, por ejemplo en `.cursor/rules/`). Está escrito en segunda persona, dirigido al agente.
> Casi todo lo que sigue **ya está documentado**: aquí solo se indica qué leer, en qué orden, qué reglas no se negocian
> y dónde está cada detalle.

---

## Contenido

0. [Contexto en pocas líneas](#0-contexto-en-pocas-líneas)
1. [Qué leer y en qué orden](#1-qué-leer-y-en-qué-orden)
2. [Reglas para construir el frontend](#2-reglas-para-construir-el-frontend)
3. [Estado de los documentos del frontend](#3-estado-de-los-documentos-del-frontend)
4. [Reglas si necesitas modificar el backend](#4-reglas-si-necesitas-modificar-el-backend)
5. [Pendientes y decisiones abiertas](#5-pendientes-y-decisiones-abiertas)
6. [Cómo coordinarse sin vernos](#6-cómo-coordinarse-sin-vernos)

---

## 0. Contexto en pocas líneas

- **Producto:** MichiPey divide una cuenta entre 1 y 20 personas y cobra a cada una con su propio QR CoDi, generado por
  la API de Pey. La app es para el personal del negocio (Flutter, Android primero).
- **Repositorio:** `CocinaPatito`. Carpetas que importan:

| Carpeta | Qué es | ¿La tocas? |
|---|---|---|
| `michi-pey-app/` | Documentación y código de la app Flutter | Sí, es tu trabajo |
| `michi-pey-lib/` | Parte del frontend | Sí |
| `michi-pey-backend/` | **El backend vigente** (.NET 10, PostgreSQL 18, RabbitMQ) | Solo con las reglas de la sección 4 |

- **La app nunca llama a Pey.** Todo pasa por el backend. La app no tiene llaves de Pey ni de nada.

---

## 1. Qué leer y en qué orden

Lee estos documentos antes de escribir código. Si dos documentos se contradicen, manda el de **número de prioridad
menor** en esta tabla.

| Prioridad | Documento | Ruta | Para qué |
|---|---|---|---|
| 1 | **Guía de consumo de la API** | [`michi-pey-backend/docs/11-consumo-api-frontend.md`](../../michi-pey-backend/docs/11-consumo-api-frontend.md) ([PDF](../../michi-pey-backend/docs/consumo-api-frontend-2026-12-10.pdf)) | **El contrato.** URLs por ambiente, sesión, todos los endpoints, errores, validaciones, SSE, flujo de cobro y lista de comprobación |
| 2 | Diferencias entre front y back | [`03-diferencias-contrato-front-back.md`](03-diferencias-contrato-front-back.md) | Dónde el documento 02 quedó distinto a lo implementado (D1–D10) y qué cambia en la app |
| 3 | Sistema de diseño | [`michi-pey-design.md`](michi-pey-design.md) | Colores, tipografía, íconos, estructura de carpetas Flutter y reglas de UX del cobro. Es obligatorio para la UI |
| 4 | Wireframes de alta fidelidad | [`high-fidelity-wireframes/`](high-fidelity-wireframes/) (flujos 01 a 05) | Qué pantallas existen y qué hace cada botón |
| 5 | Decisiones técnicas del frontend | [`01-decisiones-tecnicas-frontend.md`](01-decisiones-tecnicas-frontend.md) | Librerías elegidas (DF1–DF12) |
| 6 | Requerimientos al backend | [`02-requerimientos-api-backend.md`](02-requerimientos-api-backend.md) | Qué se pidió al backend y en qué quedó (homologado con lo implementado) |
| — | Pruebas manuales del backend | [`michi-pey-backend/docs/09-guia-pruebas-manuales.md`](../../michi-pey-backend/docs/09-guia-pruebas-manuales.md) | Cómo levantar y probar el backend en local, y la colección de Postman |
| — | Despliegue en Railway | [`michi-pey-backend/docs/10-despliegue-railway.md`](../../michi-pey-backend/docs/10-despliegue-railway.md) | Solo si necesitas entender el ambiente publicado (CORS, variables, cuenta bancaria) |

---

## 2. Reglas para construir el frontend

Cada regla cita dónde está el detalle. No las resumas a tu manera en el código: ve a la sección citada.

### 2.1 Configuración y red

| Regla | Detalle |
|---|---|
| La URL del backend **no va escrita en el código**: entra con `--dart-define=API_BASE_URL=...` | Guía 11, §1 |
| Emulador local: `http://10.0.2.2:48080`; teléfono físico: túnel de ngrok; staging: Railway (la URL la pasa el backend) | Guía 11, §1 |
| HTTP sin cifrar **solo** hacia `10.0.2.2` y **solo** en debug (network security config). Nunca para todos los dominios | Guía 11, §2.2 |
| Permiso `INTERNET` en el `AndroidManifest.xml` de release | Guía 11, §2.1 |
| En Flutter web el SSE no sirve (el navegador no manda `Authorization`): consultar la cuenta cada 3–5 s | Guía 11, §2.3 |
| JSON en `camelCase`, fechas ISO 8601 en UTC, cuerpo máximo 1 MB | Guía 11, §3 |
| **Nunca envíes campos que no estén en el contrato**: el backend responde `400` | Guía 11, §3; doc 03, D1 y D5 |

### 2.2 Sesión y tokens

| Regla | Detalle |
|---|---|
| Access token de 15 min y refresh token rotativo de 7 días; guárdalos en `flutter_secure_storage` | Guía 11, §5.1; doc 01, DF1 |
| **Refresh de un solo vuelo** (*single-flight*): si varias peticiones reciben `401` a la vez, solo una renueva. Reusar un refresh token revoca **toda** la sesión | Guía 11, §5.3; doc 01, DF6 |
| Un `401` **sin** `code` → renovar una vez; un `401 INVALID_REFRESH_TOKEN` → borrar tokens e ir a login | Guía 11, §4.1 y §5.3 |
| Un `429` en el refresh **no** es sesión vencida: no borres tokens, reintenta más tarde | Doc 03, sección 4 |
| Al arrancar: `GET /api/auth/me`; si da `401`, refresh; si falla, login | Guía 11, §5.4 y §8 |
| Logout: `POST /api/auth/logout` y borrar tokens; si el access token ya venció, borrarlos de todas formas e ir a login | Guía 11, §5.5 |

### 2.3 Errores y validaciones

| Regla | Detalle |
|---|---|
| Errores en formato RFC 9457 (`application/problem+json`). Decide el mensaje por **`status` y `code`**, nunca por `title` ni `detail` | Guía 11, §4 y tabla §4.1 |
| Un campo que falta da `422` con el `code` del campo, no `400` | Doc 03, D5 |
| Valida en la app con **las mismas reglas** que el backend antes de enviar (nombre, correo, contraseña, montos, personas) | Guía 11, §4.2 |
| Contraseña: 12 a 128 caracteres, sin saltos de línea ni tabuladores; espacios, símbolos y emojis sí; no recortar | Guía 11, §4.2; doc 03, D2 |
| Correo: se guarda en minúsculas; muéstralo como lo devuelve la API | Doc 03, D9 |

### 2.4 Dinero

| Regla | Detalle |
|---|---|
| En la app, maneja montos como **enteros en centavos**; convierte solo al leer o enviar JSON. Nunca `double` para sumar | Doc 01, DF12 |
| **No recalcules** `paidAmount`, `pendingAmount` ni el reparto de centavos: el backend es la fuente de verdad. La app solo previsualiza | Guía 11, §3 y §6.2 |
| Mínimos por persona y reparto `EQUAL`/`CUSTOM` | Guía 11, §4.2 y §6.2 |
| `title` es obligatorio al crear la cuenta; si la pantalla no lo pide, genera uno (por ejemplo `"Cuenta 14:28 · 4 personas"`) | Doc 02, §5 punto 1 |
| `bankAccountId` es opcional: sin él se usa la cuenta predeterminada | Guía 11, §6.1 y §6.2 |

### 2.5 Cuentas, QR y cobro

| Regla | Detalle |
|---|---|
| **Cada usuario solo ve sus cuentas.** La cuenta de otro usuario responde `404` igual que si no existiera | Guía 11, §3; doc 03, D6 |
| Al arrancar, ofrece retomar cobros con `GET /api/bills?status=OPEN` | Guía 11, §6.6; doc 03, D7 |
| El `qrString` se dibuja **tal cual** como QR, fondo blanco y margen amplio. No se modifica, no se recorta, no se muestra como texto | Guía 11, §6.4; doc 01, DF10; diseño §9 |
| El QR vence a los 20 min (`expiresAt`): cuenta regresiva y ocultarlo al llegar a cero | Guía 11, §6.4 |
| Entre dos QR de la misma persona deben pasar 15 s: usa `nextQrAvailableAt` para desactivar el botón; si no, `429 QR_REQUESTED_TOO_SOON` con `Retry-After` | Guía 11, §6.4 |
| **Un pago solo se confirma por el backend** (SSE o consulta). Nunca marques "Pagado" porque el usuario lo diga | Guía 11, §8 |
| Cancelar solo sin pagos y con confirmación previa | Guía 11, §6.5 |
| Flujo completo pantalla por pantalla | Guía 11, §8; doc 02, §6 |

### 2.6 Avisos en vivo (SSE)

| Regla | Detalle |
|---|---|
| `GET /api/bills/{billId}/events` con `Authorization`; leer el cuerpo como *stream* (`http` con `send()` → `StreamedResponse`) | Guía 11, §7.1; doc 01, DF6 |
| Cada aviso trae la cuenta completa: **reemplaza** el estado, no lo combines | Guía 11, §7.2 |
| `PAYMENT_FLAGGED`: avisar al personal que revise | Guía 11, §7.2 |
| Reconexión: espera creciente (1 s a 30 s) si se cae la red; de inmediato si Railway corta a los 15 min; cerrar y reconectar si en 45 s no llega ni un `PING`; con `401`, renovar sesión antes; cerrar en segundo plano. El primer aviso al reconectar siempre es `SNAPSHOT` | Guía 11, §7.3 |
| Si la cuenta es de otro usuario o no existe, responde `404` sin abrir el flujo | Guía 11, §7.1 |

### 2.7 Registro y perfil

| Regla | Detalle |
|---|---|
| Registro: **no** envíes `termsVersion`; el aviso vigente es `2026-11` y lo pone el backend | Guía 11, §5.6; doc 03, D1 |
| El registro no devuelve tokens: después, a login | Guía 11, §5.6; doc 03, D10 |
| Cambiar correo pide `currentPassword`; con error, `422 INVALID_CURRENT_PASSWORD` | Guía 11, §5.7; doc 03, D3 |
| Al cambiar el correo se cierran las sesiones de los otros teléfonos | Guía 11, §5.7; doc 03, D4 |
| Registro, login, refresh y editar perfil comparten **5 peticiones por minuto por IP** | Guía 11, §5.3; doc 03, sección 4 |

### 2.8 Seguridad y privacidad en la app

- No guardes tokens fuera de `flutter_secure_storage` y **nunca** los imprimas en logs, ni en debug.
- No registres en logs correos, contraseñas, `qrString` ni respuestas completas de la API.
- Las credenciales de prueba llegan por canal privado: **no** las pongas en código, en el repositorio, en `--dart-define`
  versionados ni en documentos (guía 11, §1).
- Revisa la salud de las dependencias antes de agregar paquetes (doc 01, sección 6).

### 2.9 Antes de entregar

Recorre la **lista de comprobación** de la guía 11, §9, y la del documento 03, sección 7.

---

## 3. Estado de los documentos del frontend

El 10 de diciembre de 2026 los documentos de `michi-pey-app/docs/` (01, 02, 03 y el sistema de diseño) se
homologaron con lo implementado en el backend y entre sí; el detalle está en el documento 03, sección 6. Puntos que
conviene recordar porque cambiaron respecto a versiones anteriores:

| Tema | Lo vigente |
|---|---|
| Registro y perfil | `register`, `GET /api/auth/me` (con `email`) y `PATCH /api/auth/me` existen; se conectan directo |
| Endpoints | Son 14 (guía 11, §6); la tabla "API" del README del backend también los lista |
| Notificaciones *push* | No existen en esta versión: solo QR CoDi y avisos SSE |
| Documento de arquitectura del frontend | Cuando se escriba, se llamará `05-arquitectura-frontend.md` |
| Carpetas de wireframes | `docs/low-fidelity-wireframes/` y `docs/high-fidelity-wireframes/` |

Si encuentras una contradicción nueva, manda la guía 11 del backend y anótala en el documento 03.

---

## 4. Reglas si necesitas modificar el backend

Primero intenta resolverlo **del lado de la app**. Si de verdad hace falta un cambio en el backend (un endpoint nuevo,
un campo nuevo), sigue estas reglas. Están en
[`michi-pey-backend/docs/00-developer-guide.md`](../../michi-pey-backend/docs/00-developer-guide.md), sección
"Reglas del proyecto", y en acuerdos del equipo.

### 4.1 Prohibiciones (no se negocian)

| # | Regla |
|---|---|
| P1 | **Prohibido el SQL dinámico.** Solo sentencias SQL constantes y parametrizadas con Dapper. Nada de concatenar ni interpolar texto en SQL, ni armar `WHERE` u `ORDER BY` según la petición |
| P2 | **No expongas secretos ni configuración.** No leas, imprimas, copies ni subas `provision/michipey.env`, `provision/michipey.keys.env`, `provision/db.env` ni variables de entorno de Railway. Nada de llaves, contraseñas ni tokens en código, documentos, logs o mensajes |
| P3 | **No modifiques `provision/db.env`**. Las contraseñas las rota el equipo a mano |
| P4 | **Inyección de dependencias siempre.** Nada que guarde datos se registra como Singleton, y **está prohibido** usar Singleton en login, logout, refresh o cualquier manejo de sesión. Los servicios de aplicación son `Scoped` |
| P5 | **Git lo maneja el equipo a mano.** El agente no hace commits, push, merges ni cambios de rama a menos que la persona se lo pida explícitamente en ese momento |
| P6 | No cambies el contrato existente (rutas, nombres de campos, códigos de error, estados HTTP) sin acordarlo con el backend. Agregar es aceptable; cambiar o quitar rompe la app |

### 4.2 Arquitectura y dónde va cada cosa

El backend es hexagonal. Identificadores, comentarios y documentación XML **en inglés**; cada miembro público lleva
`<summary>`. Estructura en el [README del backend](../../michi-pey-backend/README.md), sección "Estructura", y
diagramas en [`06-architecture-diagram.md`](../../michi-pey-backend/docs/06-architecture-diagram.md).

Para **agregar un endpoint**, normalmente se toca:

| Capa | Archivo | Qué |
|---|---|---|
| Dominio | `src/MichiPey.Domain/Common/DomainErrors.cs` | Códigos de error nuevos (`UPPER_SNAKE_CASE`) |
| Aplicación | `src/MichiPey.Application/<Área>/` | Caso de uso (clase `Scoped`), reglas de validación |
| Aplicación | `src/MichiPey.Application/Abstractions/Persistence.cs` | Método nuevo en la interfaz del repositorio |
| Aplicación | `src/MichiPey.Application/DependencyInjection.cs` | Registrar el servicio con `AddScoped` |
| Infraestructura | `src/MichiPey.Infrastructure/Persistence/*Repositories.cs` y `Rows.cs` | SQL **constante** y fila de lectura |
| API | `src/MichiPey.Api/Contracts/ApiContracts.cs` | Records de petición y respuesta, **y** su `[JsonSerializable]` en `ApiJsonContext` (si falta, falla en ejecución) |
| API | `src/MichiPey.Api/Endpoints/Endpoints.cs` | La ruta; el usuario siempre sale del token, nunca del cuerpo |
| API | `src/MichiPey.Api/Infrastructure/ApiErrorHandler.cs` | Estado HTTP de cada código nuevo (por defecto `422`) |

Reglas de diseño que ya sigue todo el backend:

- **Cuentas por usuario:** todo endpoint nuevo sobre cuentas filtra por el usuario del token y responde `404` (no `403`)
  si la cuenta es de otro (guía 11, §3).
- **Campos desconocidos se rechazan** (`400`): el contexto JSON tiene `JsonUnmappedMemberHandling.Disallow`.
- **Endpoints anónimos o sensibles** (registro, login, cambios de credenciales) llevan el límite de intentos
  `LoginRateLimit`.
- **Dinero** en `decimal` y `numeric(14,2)` con `currency_code`. **Hora** con `TimeProvider`, nunca `DateTime.Now`.
- **Bitácora:** cambios de datos sensibles se registran en `audit_log` sin datos personales en claro.
- **Datos personales** (correo) cifrados con AES-256-GCM y buscados por hash HMAC; contraseñas con Argon2id.

### 4.3 Base de datos

- Migraciones en `michi-pey-backend/db/migrations/`, numeradas (`0001_schema.sql`, `0002_app_role_privileges.sql`). Un
  cambio de esquema es un archivo **nuevo** (`0003_...sql`); nunca edites una migración ya aplicada.
- La API se conecta con el rol `michipey_app`, que solo tiene los permisos que da `0002`. Una tabla nueva necesita sus
  `GRANT` en la misma migración.
- Las migraciones (y las tablas de Wolverine) se aplican con `dotnet run --project src/MichiPey.Tools -- migrate`. En
  local lo hace `provision/bootstrap.sh` (README del backend, "Arranque local", paso 4); en Railway, el manual 10.

### 4.4 Paquetes NuGet

- Versiones centralizadas en `Directory.Packages.props`. Hay archivos `packages.lock.json` y la imagen de Docker
  restaura en modo bloqueado: **si agregas o cambias un paquete, regenera los lock files** o el despliegue falla.
- Los avisos se tratan como errores (`TreatWarningsAsErrors`), incluidas las vulnerabilidades de NuGet (`NU1903`).
- `Microsoft.Bcl.Cryptography` está fijado en `10.0.16` por la CVE-2026-128145; no lo bajes.

### 4.5 Pruebas

- xUnit v3, Shouldly, NSubstitute y WireMock, en `michi-pey-backend/tests/`.
- Todo cambio lleva pruebas unitarias; si toca SQL, también de integración en `MichiPey.Infrastructure.Tests`.
- Corre todas con `bash /vagrant/scripts/test.sh` dentro del contenedor (README del backend). Las de base de datos se
  saltan si no hay `MICHIPEY_TEST_DB_*`; para entregar deben correr y pasar todas.

### 4.6 Documentación que se actualiza junto con el código

| Si cambias… | Actualiza |
|---|---|
| Cualquier cosa del contrato (ruta, campo, error, regla) | Guía 11 y, si cambia algo respecto al documento 02, el documento 03 |
| Endpoints | Tabla "API" del README del backend y tabla §6 de la guía 11 |
| Comportamiento que se prueba a mano | Guía 09 y la colección `michi-pey-backend/tests/postman/MichiPey.postman_collection.json` |

- Los **PDF** de `michi-pey-backend/docs/` se generan desde los `.md` con una herramienta que no está en el
  repositorio. El `.md` es la fuente de verdad: actualízalo y avisa que el PDF quedó atrasado.
- La colección de Postman también se generó con un script fuera del repositorio: **edita el JSON directo**. Los archivos
  de ambiente (`*.postman_environment.json`) se suben **con valores vacíos**; nunca subas correos, contraseñas ni tokens.

---

## 5. Pendientes y decisiones abiertas

| Tema | Estado | Dónde |
|---|---|---|
| Límite de 5 peticiones por minuto **por IP**, compartido por los teléfonos en el mismo Wi-Fi | **Por decidir** entre ambos equipos; la app debe tolerar `429` en el refresh de todos modos | Doc 03, sección 4 |
| Cuenta bancaria predeterminada en Railway (`seed-bank-account`) | Por confirmar que se corrió; sin ella, crear cuentas falla | Doc 03, sección 5; manual 10 |
| URL de Railway y credenciales de prueba | Las pasa el backend por canal privado | Guía 11, §1 |

---

## 6. Cómo coordinarse sin vernos

- **El contrato vive en la guía 11.** Si la app necesita algo distinto, escríbelo como diferencia nueva en el documento
  03 (D11, D12…) con el mismo formato: qué se pidió, qué hace el backend, qué cambia en la app, pantalla.
- Si el agente cambia el backend, deja en el mismo documento 03 (o en uno nuevo numerado en `michi-pey-app/docs/`) una
  nota corta: qué cambió, por qué, qué pruebas corrió y qué documentos actualizó.
- Nunca pongas secretos en esas notas, en mensajes ni en capturas.
- Ante la duda entre adivinar y preguntar: **pregunta a la persona**, y que ella lo lleve al equipo de backend.
