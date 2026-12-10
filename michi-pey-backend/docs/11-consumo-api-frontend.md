# Guía de consumo de la API para el frontend

Todo lo que la app de MichiPey (Flutter, Android primero) necesita para hablar con el backend. Describe el contrato
HTTP exacto: direcciones, encabezados, cuerpos, respuestas, errores, avisos en vivo y el flujo de cobro completo.

Fecha: 6 de diciembre de 2026; actualizada el 10 de diciembre de 2026 con el registro desde la app y la edición del
perfil (5.4, 5.6 y 5.7), las cuentas de cada usuario (3) y el listado de cuentas abiertas (6.6). Los ejemplos de respuesta salen de la API real corriendo con la misma imagen que se publica en
Railway.

La guía describe **qué** pedir y **qué** llega. No incluye código de la app: el diseño de pantallas y la estructura de
Flutter están en `michi-pey-app/docs/michi-pey-design.md`.

## Contenido

1. [Direcciones por ambiente](#1-direcciones-por-ambiente)
2. [Requisitos en Android (y en navegador)](#2-requisitos-en-android-y-en-navegador)
3. [Reglas generales de la API](#3-reglas-generales-de-la-api)
4. [Errores](#4-errores)
5. [Sesión: login, tokens, renovación y logout](#5-sesión-login-tokens-renovación-y-logout)
6. [Referencia de endpoints](#6-referencia-de-endpoints)
7. [Avisos en vivo (SSE)](#7-avisos-en-vivo-sse)
8. [Flujo de cobro paso a paso](#8-flujo-de-cobro-paso-a-paso)
9. [Lista de comprobación antes de entregar](#9-lista-de-comprobación-antes-de-entregar)

---

## 1. Direcciones por ambiente

La app **no debe tener la dirección escrita en el código**: recíbanla como configuración al compilar (en Flutter, con
`--dart-define`, por ejemplo `--dart-define=API_BASE_URL=https://...`) para cambiar de ambiente sin tocar código.

| Ambiente | Dónde corre la app | `API_BASE_URL` | Notas |
|---|---|---|---|
| Local, **emulador** Android | Emulador en la misma computadora que el contenedor | `http://10.0.2.2:48080` | `10.0.2.2` es la computadora vista desde el emulador. Es HTTP sin cifrar: ver 2.2 |
| Local, **teléfono físico** | Teléfono real | `https://<su-dominio>.ngrok-free.dev` | El puerto 48080 solo escucha en la propia computadora; el teléfono llega por el túnel de ngrok (`scripts/tunnel.sh`) |
| **Railway** (staging) | Emulador o teléfono | `https://<dominio>.up.railway.app` | Se lo pasa el equipo de backend al terminar el manual 10 |

Todas las rutas de esta guía se escriben **después** de esa dirección, sin `/` doble. Ejemplo:
`https://api-production-1234.up.railway.app/api/auth/login`.

Las credenciales de prueba (correo y contraseña del personal) se las pasa el equipo de backend **por un canal privado**.
No las pongan en el código ni en el repositorio.

---

## 2. Requisitos en Android (y en navegador)

### 2.1 Permiso de Internet

Las compilaciones *release* de Android necesitan declarar el permiso de Internet en
`android/app/src/main/AndroidManifest.xml` (`android.permission.INTERNET`). En *debug* Flutter lo agrega solo; en
*release* no, y sin él ninguna petición sale.

### 2.2 HTTP sin cifrar solo en local

Android 9 o superior bloquea `http://` por defecto. Railway y ngrok usan `https://`, así que no requieren nada. Solo
para el emulador con `http://10.0.2.2:48080` deben permitir tráfico sin cifrar **únicamente hacia `10.0.2.2`** y
**únicamente en compilación debug**, con una *network security config* de Android. Nunca lo permitan para todos los dominios.

### 2.3 Navegador (Flutter web)

Android no usa CORS. Si alguien corre la app en un navegador:

1. El backend debe tener su origen exacto en `CORS_ALLOWED_ORIGINS` (manual 10, parte 4.1). Sin eso, el navegador
   bloquea las respuestas.
2. Los avisos en vivo (SSE) **no funcionan en navegador** con este backend: el `EventSource` de los navegadores no puede
   mandar el encabezado `Authorization`. En web, consulten `GET /api/bills/{billId}` cada 3 a 5 segundos mientras la
   cuenta esté abierta.

---

## 3. Reglas generales de la API

| Tema | Regla |
|---|---|
| Formato | JSON en UTF-8. Peticiones con cuerpo: encabezado `Content-Type: application/json` |
| Nombres | `camelCase` (por ejemplo `totalAmount`, `splitMethod`) |
| Campos desconocidos | **Se rechazan** con `400`. Manden solo los campos de esta guía |
| Autenticación | Todo, salvo registro, login, refresh, health y el webhook de Pey, requiere `Authorization: Bearer <accessToken>` |
| Identificadores | UUID en texto, por ejemplo `"01a24d6d-077a-7a09-a756-c3e3babe38df"` |
| Montos | Números JSON con hasta 2 decimales, en pesos (`333.34`). Pueden llegar como `1000.00` o `0`. Muéstrenlos con 2 decimales. **No sumen ni resten montos en la app**: el backend ya manda `paidAmount` y `pendingAmount` |
| Moneda | Solo `MXN` |
| Fechas | ISO 8601 con zona, en UTC, por ejemplo `"2026-12-06T22:15:20.693907+00:00"`. Conviértanlas a la hora local solo para mostrarlas. Para cuentas regresivas, comparen contra la hora actual en UTC |
| Estados | Texto en mayúsculas: cuenta `OPEN`, `SETTLED` o `CANCELLED`; persona `PENDING` o `PAID`; reparto `EQUAL` o `CUSTOM` |
| Tamaño | Cuerpo máximo de 1 MB |
| Cuentas de cada usuario | Cada usuario **solo ve y opera las cuentas que él creó**. La cuenta de otro usuario responde `404`, igual que una que no existe: consultarla, verla en vivo, pedir QR o cancelarla |
| HTTPS | En Railway y ngrok siempre `https://` |

---

## 4. Errores

Todos los errores llegan con `Content-Type: application/problem+json` y este formato (RFC 9457):

```json
{
  "type": "https://michipey.dev/errors/shares_do_not_match_total",
  "title": "Custom shares must add up to the total.",
  "status": 422,
  "code": "SHARES_DO_NOT_MATCH_TOTAL",
  "traceId": "0HNQJSPDI388B:00000001"
}
```

- **Decidan siempre con `status` y `code`**, nunca con `title`: `title` está en inglés, es para depurar y puede cambiar.
- Algunos errores **no traen `code`**: el `401` de token vencido o ausente, casi siempre el `400` de JSON mal formado o
  con campos de más, el `404` de una cuenta inexistente y el `429` del límite de login.
- `traceId` sirve para que el backend encuentre el error en sus logs: muéstrenlo en pantallas de error técnico o
  guárdenlo en sus logs.

### 4.1 Tabla de errores

| HTTP | `code` | Cuándo | Qué hacer en la app |
|---|---|---|---|
| 400 | (ninguno) o `INVALID_REQUEST` | JSON mal formado, tipo incorrecto o campo que no existe | Error de programación: revisen el cuerpo |
| 401 | (ninguno) | Falta el token, venció o no es válido; o el usuario fue desactivado | Renovar sesión (5.3) y repetir una vez |
| 401 | `INVALID_CREDENTIALS` | Correo o contraseña incorrectos, o usuario desactivado | "Correo o contraseña incorrectos" |
| 401 | `INVALID_REFRESH_TOKEN` | Refresh vencido, revocado o reusado | Borrar tokens e ir a login |
| 404 | (ninguno) | La cuenta no existe o la creó otro usuario | "La cuenta no existe" y volver |
| 404 | `BILL_NOT_FOUND` | La cuenta no existe o la creó otro usuario (al emitir QR o cancelar) | Igual que arriba |
| 404 | `PARTICIPANT_NOT_FOUND` | La persona no es de esa cuenta | Recargar la cuenta |
| 409 | `BILL_NOT_OPEN` | La cuenta ya está pagada o cancelada | Recargar y mostrar su estado |
| 409 | `BILL_HAS_PAYMENTS` | Se intentó cancelar una cuenta con pagos | "No se puede cancelar: ya hay pagos" |
| 409 | `PARTICIPANT_ALREADY_PAID` | Se pidió QR para alguien que ya pagó | Recargar; mostrar "Pagado" |
| 409 | `CONCURRENT_UPDATE` | Dos peticiones cambiaron lo mismo a la vez | Reintentar una vez |
| 409 | `EMAIL_ALREADY_IN_USE` | Al registrarse o cambiar el correo, ese correo ya tiene cuenta | "Ese correo ya está registrado" |
| 422 | `INVALID_AMOUNT` | Monto en cero, negativo o con más de 2 decimales | Validar el campo |
| 422 | `UNSUPPORTED_CURRENCY` | Moneda distinta de `MXN` | Error de programación |
| 422 | `INVALID_PARTICIPANT_COUNT` | Menos de 1 o más de 20 personas | Validar antes de enviar |
| 422 | `SHARE_BELOW_MINIMUM` | Una parte queda debajo del mínimo (4.2) | Mostrar el mínimo |
| 422 | `SHARES_DO_NOT_MATCH_TOTAL` | En `CUSTOM`, las partes no suman el total | Mostrar la diferencia |
| 422 | `INVALID_SPLIT_INPUT` | `splitMethod` no es `EQUAL`/`CUSTOM`, o los montos no corresponden al método | Error de programación |
| 422 | `INVALID_TEXT` | Título, etiqueta o nombre vacíos o demasiado largos | Validar el campo |
| 422 | `INVALID_EMAIL` | Correo con formato no válido | Validar el campo |
| 422 | `WEAK_PASSWORD` | Contraseña de menos de 12 o más de 128 caracteres, o con saltos de línea o tabuladores | Validar el campo |
| 422 | `TERMS_NOT_ACCEPTED` | Registro con `acceptedTerms` en `false` | Error de programación: no dejar enviar sin aceptar |
| 422 | `INVALID_CURRENT_PASSWORD` | Cambio de correo sin la contraseña actual o con una incorrecta | "La contraseña actual no es correcta" |
| 429 | `QR_REQUESTED_TOO_SOON` | Se pidió otro QR para la misma persona antes de 15 s | Esperar `retryAfterSeconds` (también en el encabezado `Retry-After`) |
| 429 | (ninguno) | Más de 5 intentos por minuto desde la misma IP sumando login, refresh, registro y cambios de perfil | "Demasiados intentos, espera un minuto" |
| 502 | `PEY_REJECTED` | Pey rechazó la petición | "No se pudo generar el QR"; avisar al equipo de backend |
| 503 | `PEY_UNAVAILABLE` | Pey no responde | "Intenta de nuevo en unos segundos" |
| 503 | `PEY_NOT_CONFIGURED` | El servidor no tiene API key de Pey | Avisar al equipo de backend |
| 500 | `INTERNAL_ERROR` | Error inesperado | Mensaje genérico con el `traceId` |

### 4.2 Reglas de validación (para validar antes de enviar)

| Campo | Regla |
|---|---|
| `title` | 1 a 80 caracteres (se recortan espacios al inicio y al final) |
| `label` de persona | Opcional; 1 a 40 caracteres. Si se omite o va vacío, el backend pone `Persona N` según su posición |
| Personas | 1 a 20 |
| Monto mínimo por persona | 1 persona: $0.01 · 2 a 5 personas: $10.00 · 6 a 20 personas: $20.00 |
| `totalAmount` | Mayor que 0, máximo 2 decimales |
| `CUSTOM` | Cada persona lleva `amount` y la suma debe ser exactamente `totalAmount` |
| `EQUAL` | Las personas **no** llevan `amount`. Los centavos que sobran se reparten de uno en uno empezando por la persona 1 (1000 entre 3 = 333.34, 333.33, 333.33) |
| `displayName` | 1 a 80 caracteres (se recortan espacios al inicio y al final) |
| `email` | Un solo correo, sin espacios, con dominio que tenga punto (`caja@negocio.mx`), máximo 254 caracteres. El backend lo guarda en minúsculas |
| `password` | 12 a 128 caracteres, sin saltos de línea, tabuladores ni otros caracteres de control. Espacios, símbolos, acentos y emojis sí se aceptan y no se recortan. No se piden mayúsculas, números ni símbolos: frases largas son mejores que símbolos raros |

---

## 5. Sesión: login, tokens, renovación y logout

### 5.1 Tokens

| Token | Dura | Uso |
|---|---|---|
| `accessToken` | **15 minutos** | En cada petición: `Authorization: Bearer <accessToken>` |
| `refreshToken` | **7 días** | Solo para pedir tokens nuevos (`/api/auth/refresh`) y para cerrar sesión |

Guarden **los dos** en almacenamiento seguro del sistema (en Android, el Keystore; en Flutter, por ejemplo,
`flutter_secure_storage`). Nunca en `SharedPreferences` en texto plano ni en logs. **Nunca guarden la contraseña.**

### 5.2 Login

`POST /api/auth/login` (sin `Authorization`)

```json
{ "email": "cajero@negocio.mx", "password": "su-contraseña" }
```

Respuesta `200`:

```json
{
  "accessToken": "eyJhbGciOiJFUzI1NiIsInR5cCI6IkpXVCJ9...",
  "accessTokenExpiresAt": "2026-12-06T22:30:20.1+00:00",
  "refreshToken": "q9c1...",
  "refreshTokenExpiresAt": "2026-12-13T22:15:20.1+00:00",
  "displayName": "Ana López"
}
```

Errores: `401 INVALID_CREDENTIALS`; `429` sin `code` (más de 5 intentos por minuto).

### 5.3 Renovar la sesión

`POST /api/auth/refresh` (sin `Authorization`)

```json
{ "refreshToken": "<el refreshToken guardado>" }
```

Respuesta `200`: el mismo formato del login, con **dos tokens nuevos**. Reemplacen los dos guardados.

Reglas que deben respetar, o la sesión se cierra:

1. **Cada refresh token sirve una sola vez.** Al usarlo, el backend lo cambia por uno nuevo.
2. **Si se usa un refresh token viejo, el backend asume robo y revoca toda la sesión**: el viejo y el nuevo dan
   `401 INVALID_REFRESH_TOKEN`. Por eso **nunca hagan dos refresh al mismo tiempo**. Si varias peticiones reciben `401`
   a la vez, solo una debe renovar; las demás esperan el resultado y repiten con el token nuevo.
3. Cuándo renovar: al recibir `401` sin `code`, o un poco antes de `accessTokenExpiresAt` (por ejemplo, 1 minuto
   antes). Repitan la petición original **una sola vez**; si vuelve a dar `401`, manden a login.
4. Si el refresh responde `401 INVALID_REFRESH_TOKEN`, borren los tokens y manden a login.
5. Login, refresh, registro y cambio de perfil comparten el límite de 5 por minuto por IP.

### 5.4 Usuario actual

`GET /api/auth/me` → `200`:

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

Útil al abrir la app para comprobar que la sesión guardada sigue viva, y en la pantalla de Configuración. Se lee de la
base en cada llamada: un nombre o correo recién cambiado aparece de inmediato. Si el usuario fue desactivado responde
`401`.

### 5.5 Cerrar sesión

`POST /api/auth/logout` **con** `Authorization: Bearer <accessToken>`

```json
{ "refreshToken": "<el refreshToken guardado>" }
```

Respuesta `204` sin cuerpo. Después borren los tokens guardados. Si el access token ya venció, borren los tokens de
todas formas y vayan a login.

### 5.6 Registrarse

`POST /api/auth/register` (sin `Authorization`)

```json
{
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx",
  "password": "una-contraseña-larga",
  "acceptedTerms": true
}
```

Respuesta `201` (encabezado `Location: /api/auth/me`):

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

- Los cuatro campos son obligatorios. Si falta uno, responde `422` con el `code` de ese campo (por ejemplo, sin
  `acceptedTerms` da `TERMS_NOT_ACCEPTED`). **No manden `termsVersion`** ni otro campo: eso se rechaza con `400`.
  La versión del aviso de privacidad la asigna el backend (hoy `2026-11`); la app debe mostrar ese aviso.
- `acceptedTerms` debe ser `true`; con `false` responde `422 TERMS_NOT_ACCEPTED`.
- No devuelve tokens: después del registro manden a login (pantalla "¡Cuenta creada con éxito!" → login).
- Errores: `409 EMAIL_ALREADY_IN_USE`, `422 INVALID_TEXT`, `422 INVALID_EMAIL`, `422 WEAK_PASSWORD`,
  `422 TERMS_NOT_ACCEPTED`, `429` sin `code`.
- **El registro es abierto** (decisión del 10 de diciembre de 2026): cualquier persona con la app crea un usuario activo
  del negocio. Cada usuario solo ve y opera las cuentas que él creó (3).

### 5.7 Editar el perfil

`PATCH /api/auth/me` **con** `Authorization: Bearer <accessToken>`. Manden solo lo que cambia (al menos uno de
`displayName` o `email`); el usuario siempre es el del token.

Cambiar el nombre:

```json
{ "displayName": "Cocina Patito CDMX" }
```

Cambiar el correo (pide la contraseña actual, porque el correo es el usuario del login):

```json
{ "email": "hola@cocinapatito.mx", "currentPassword": "una-contraseña-larga" }
```

Respuesta `200` con el perfil completo, el mismo formato que `GET /api/auth/me`.

- Al cambiar el correo, **esta sesión sigue abierta** y se cierran las de los demás teléfonos del mismo usuario (su
  refresh dará `401 INVALID_REFRESH_TOKEN`). A partir de ese momento el login es con el correo nuevo.
- La contraseña no se cambia aquí; `currentPassword` solo se usa para confirmar el cambio de correo.
- Cuerpo vacío (`{}`) o con otros campos: `400`.
- Errores: `401` sin `code` (token vencido o usuario desactivado), `409 EMAIL_ALREADY_IN_USE`, `422 INVALID_TEXT`,
  `422 INVALID_EMAIL`, `422 INVALID_CURRENT_PASSWORD`, `429` sin `code`.

---

## 6. Referencia de endpoints

| Método | Ruta | Requiere sesión | Respuesta correcta |
|---|---|---|---|
| GET | `/health/ready` | No | `200`, texto `Healthy` |
| POST | `/api/auth/register` | No | `201` perfil |
| POST | `/api/auth/login` | No | `200` tokens |
| POST | `/api/auth/refresh` | No | `200` tokens |
| POST | `/api/auth/logout` | Sí | `204` |
| GET | `/api/auth/me` | Sí | `200` perfil |
| PATCH | `/api/auth/me` | Sí | `200` perfil |
| GET | `/api/bank-accounts` | Sí | `200` lista |
| POST | `/api/bills` | Sí | `201` cuenta |
| GET | `/api/bills?status=OPEN` | Sí | `200` lista |
| GET | `/api/bills/{billId}` | Sí | `200` cuenta |
| POST | `/api/bills/{billId}/participants/{participantId}/qr` | Sí | `201` QR |
| POST | `/api/bills/{billId}/cancel` | Sí | `204` |
| GET | `/api/bills/{billId}/events` | Sí | `200` flujo SSE |

`POST /webhooks/pey` es solo para Pey: la app nunca lo llama.

### 6.1 Cuentas receptoras

`GET /api/bank-accounts` → `200`:

```json
[
  {
    "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
    "peyBankAccountId": "01JABCDEFGHJKMNPQRSTVWXYZ0",
    "alias": "Cuenta principal",
    "clabeLast4": "1234",
    "codiStatus": "ACTIVE",
    "isDefault": true
  }
]
```

Solo sirve si el negocio tiene varias cuentas y quieren elegir una (`bankAccountId` al crear la cuenta). Si no mandan
`bankAccountId`, se usa la de `isDefault: true`. `clabeLast4` puede ser `null`.

### 6.2 Crear una cuenta

`POST /api/bills`

Partes iguales:

```json
{
  "title": "Mesa 4",
  "totalAmount": 1000.00,
  "currencyCode": "MXN",
  "splitMethod": "EQUAL",
  "participants": [ {}, { "label": "Ana" }, {} ]
}
```

Montos distintos:

```json
{
  "title": "Mesa 5",
  "totalAmount": 300,
  "splitMethod": "CUSTOM",
  "participants": [ { "label": "Luis", "amount": 120.50 }, { "amount": 179.50 } ]
}
```

| Campo | Tipo | Obligatorio | Nota |
|---|---|---|---|
| `title` | texto | Sí | 1 a 80 caracteres |
| `totalAmount` | número | Sí | Máximo 2 decimales |
| `splitMethod` | texto | Sí | `EQUAL` o `CUSTOM` |
| `participants` | lista | Sí | 1 a 20 elementos, en el orden en que se mostrarán |
| `participants[].label` | texto | No | Apodo, no el nombre real |
| `participants[].amount` | número | Solo en `CUSTOM` | — |
| `currencyCode` | texto | No | Solo `MXN` (valor por defecto) |
| `bankAccountId` | UUID | No | `id` de 6.1; si falta, la cuenta predeterminada |

Respuesta `201` (encabezado `Location: /api/bills/{id}`), la **cuenta**:

```json
{
  "id": "01a24d6d-077a-7a09-a756-c3e3babe38df",
  "title": "Mesa 4",
  "status": "OPEN",
  "currencyCode": "MXN",
  "totalAmount": 1000.00,
  "paidAmount": 0,
  "pendingAmount": 1000.00,
  "splitMethod": "EQUAL",
  "createdAt": "2026-12-06T22:15:20.693907+00:00",
  "settledAt": null,
  "cancelledAt": null,
  "participants": [
    {
      "id": "01a24d6d-0784-7b3e-8c2a-5d0e6f7a8b91",
      "position": 1,
      "label": "Persona 1",
      "shareAmount": 333.34,
      "status": "PENDING",
      "paidAt": null,
      "activeQr": null,
      "nextQrAvailableAt": null
    }
  ]
}
```

(El ejemplo muestra solo la primera persona; llegan todas, ordenadas por `position`.)

| Campo de la persona | Significado |
|---|---|
| `shareAmount` | Lo que paga esa persona |
| `status` | `PENDING` o `PAID` |
| `paidAt` | Cuándo pagó, o `null` |
| `activeQr` | El QR que se puede escanear **ahora**, o `null` (ver 6.4) |
| `nextQrAvailableAt` | Desde cuándo se puede pedir un QR nuevo para esa persona, o `null` si ya se puede |

### 6.3 Consultar una cuenta

`GET /api/bills/{billId}` → `200` con la cuenta (mismo formato que 6.2), o `404` sin cuerpo útil si no existe o la
creó otro usuario.

Úsenlo al abrir la pantalla de una cuenta, al volver de segundo plano y como respaldo si los avisos en vivo fallan.

### 6.4 Emitir el QR de una persona

`POST /api/bills/{billId}/participants/{participantId}/qr`, **sin cuerpo**.

Respuesta `201`:

```json
{
  "attemptId": "01a24d6e-1f2a-7c3b-9d4e-5f6a7b8c9d0e",
  "qrString": "<texto CoDi generado por Pey; puede ser largo>",
  "amount": 333.34,
  "issuedAt": "2026-12-06T22:16:00.12+00:00",
  "expiresAt": "2026-12-06T22:36:00.12+00:00"
}
```

| Campo | Qué hacer |
|---|---|
| `qrString` | **Dibújenlo tal cual como código QR** (por ejemplo, con el paquete `qr_flutter`). No lo modifiquen, no lo recorten, no lo decodifiquen ni lo muestren como texto. Fondo blanco y margen amplio, como pide el diseño |
| `amount` | Monto que verá el banco del pagador |
| `expiresAt` | El QR vence 20 minutos después de emitido. Muestren la cuenta regresiva hasta esta hora; al llegar a cero, oculten el QR |

Reglas:

- Una persona tiene **a lo sumo un QR activo**. Pedir otro **reemplaza** el anterior, que deja de servir.
- Entre dos QR de la **misma** persona deben pasar al menos **15 segundos**. Antes de eso: `429 QR_REQUESTED_TOO_SOON`
  con `retryAfterSeconds` y encabezado `Retry-After`. Usen `nextQrAvailableAt` de la cuenta para desactivar el botón
  hasta esa hora.
- Si la persona ya pagó: `409 PARTICIPANT_ALREADY_PAID`. Si la cuenta no está abierta: `409 BILL_NOT_OPEN`.
- La app **nunca** llama a Pey: todo pasa por este endpoint.

### 6.5 Cancelar una cuenta

`POST /api/bills/{billId}/cancel`, **sin cuerpo** → `204`.

Solo se puede si la cuenta está `OPEN` y **nadie ha pagado**. Si no: `409 BILL_HAS_PAYMENTS` o `409 BILL_NOT_OPEN`.
Pidan confirmación al usuario antes de cancelar.

### 6.6 Cuentas abiertas del usuario

`GET /api/bills?status=OPEN` → `200` con las cuentas **abiertas que creó el usuario del token**, de la más nueva a la
más vieja, máximo 50:

```json
[
  {
    "id": "01a24d6d-077a-7a09-a756-c3e3babe38df",
    "title": "Mesa 4",
    "status": "OPEN",
    "currencyCode": "MXN",
    "totalAmount": 1000.00,
    "paidAmount": 333.34,
    "pendingAmount": 666.66,
    "splitMethod": "EQUAL",
    "participantCount": 3,
    "paidCount": 1,
    "createdAt": "2026-12-10T18:15:20.693907+00:00"
  }
]
```

- Úsenlo para retomar un cobro si la app se cerró, se reinstaló o el usuario entró desde otro teléfono **con el mismo
  usuario**. Con el `id`, abran la cuenta (6.3) y reconecten los avisos en vivo (7).
- Si no tiene cuentas abiertas, llega `[]`.
- `status` es obligatorio y por ahora solo acepta `OPEN`. Sin él o con otro valor: `400`.
- Es un resumen: el detalle de las personas y sus QR está en `GET /api/bills/{billId}`.

---

## 7. Avisos en vivo (SSE)

Para que la pantalla cambie sola cuando alguien paga, la app abre una conexión que el servidor mantiene abierta y por
la que manda avisos (*Server-Sent Events*).

### 7.1 Petición

```text
GET /api/bills/{billId}/events
Authorization: Bearer <accessToken>
Accept: text/event-stream
```

Si la cuenta no existe o la creó otro usuario, responde `404` sin abrir el flujo.

La respuesta `200` no termina: llegan bloques de texto separados por una línea vacía. Cada bloque trae una línea
`event:` y una línea `data:` con JSON:

```text
event: bill
data: {"change":"SNAPSHOT","bill":{ ...la cuenta completa, formato 6.2... }}

event: ping
data: {"change":"PING","bill":null}

event: bill
data: {"change":"PARTICIPANT_PAID","bill":{ ...la cuenta completa, ya actualizada... }}
```

En Android lean el cuerpo como flujo (*stream*), línea por línea, con un cliente HTTP que permita encabezados (en
Flutter, `package:http` con `send()` y la respuesta `StreamedResponse`). Junten las líneas hasta la línea vacía y
procesen el bloque.

### 7.2 Avisos

| `change` | `event` | Cuándo | Qué hacer |
|---|---|---|---|
| `SNAPSHOT` | `bill` | Siempre es el **primero**, al conectarse | Pintar la cuenta completa |
| `PING` | `ping` | Cada 20 s sin cambios (`bill` es `null`) | Nada; solo mantiene viva la conexión |
| `QR_ISSUED` | `bill` | Se emitió un QR (desde este u otro teléfono) | Reemplazar la cuenta |
| `QR_EXPIRED` | `bill` | Venció un QR | Reemplazar la cuenta; el botón de QR nuevo vuelve a estar disponible |
| `PARTICIPANT_PAID` | `bill` | Una persona pagó | Reemplazar la cuenta; marcar "Pagado" |
| `BILL_SETTLED` | `bill` | Pagó la última persona | Reemplazar la cuenta y mostrar "Cuenta pagada". **El servidor cierra el flujo** |
| `BILL_CANCELLED` | `bill` | Se canceló la cuenta | Mostrar "Cancelada". **El servidor cierra el flujo** |
| `PAYMENT_FLAGGED` | `bill` | Llegó un pago que necesita revisión (por ejemplo, un monto distinto) | Reemplazar la cuenta y avisar al personal que revise |

Regla simple: **cada aviso `bill` trae la cuenta completa y actual: reemplacen todo el estado con ella.** No intenten
aplicar cambios parciales.

Si la cuenta no existe o la creó otro usuario, la petición responde `404` y el flujo no se abre (7.1).

### 7.3 Reconexión

La conexión se cierra en estos casos, y la app debe saber qué hacer:

| Caso | Qué hacer |
|---|---|
| Después de `BILL_SETTLED` o `BILL_CANCELLED` | Nada: la cuenta terminó |
| Se cortó la red | Reconectar con espera creciente (1 s, 2 s, 5 s, 10 s, máximo 30 s) |
| **Railway corta toda conexión HTTP a los 15 minutos** | Reconectar de inmediato |
| No llega nada (ni `PING`) en 45 s | Cerrar y reconectar |
| La conexión responde `401` | Renovar la sesión (5.3) y reconectar |
| La app pasa a segundo plano | Cerrar la conexión; al volver, reconectar |

Al reconectar no se pierde nada: el primer aviso siempre es un `SNAPSHOT` con el estado actual.

Si el flujo falla varias veces seguidas, usen como respaldo `GET /api/bills/{billId}` cada 3 a 5 segundos mientras la
cuenta esté `OPEN`.

---

## 8. Flujo de cobro paso a paso

| # | Pantalla o momento | Llamada | Qué mostrar |
|---|---|---|---|
| 1 | Abrir la app | Si hay tokens guardados: `GET /api/auth/me` (con renovación si da `401`) | Si funciona, ir al inicio; si no, login |
| 2 | Login (o registro antes, 5.6) | `POST /api/auth/login` | Errores: credenciales incorrectas o demasiados intentos |
| 3 | Nueva cuenta | `POST /api/bills` | Validar antes con las reglas de 4.2 |
| 4 | Detalle de la cuenta | Abrir SSE `GET /api/bills/{id}/events` | Lista de personas con monto y estado; totales `paidAmount` y `pendingAmount` |
| 5 | Cobrar a una persona | `POST .../participants/{participantId}/qr` | Pantalla del QR: `qrString` dibujado, monto y cuenta regresiva hasta `expiresAt` |
| 6 | La persona paga en su banco | (nada; llega por SSE) | `PARTICIPANT_PAID`: cerrar el QR, marcar "Pagado" |
| 7 | Venció el QR sin pago | (llega `QR_EXPIRED` por SSE; la cuenta regresiva también llega a cero) | Botón "Generar QR nuevo", activo desde `nextQrAvailableAt` |
| 8 | Pagaron todos | (llega `BILL_SETTLED`) | "Cuenta pagada"; cerrar el flujo |
| 9 | Cancelar (solo sin pagos) | `POST /api/bills/{id}/cancel` | Confirmación previa; luego "Cancelada" |
| 10 | Configuración | `GET /api/auth/me`; al guardar, `PATCH /api/auth/me` (5.7) | Nombre y correo actuales |
| 11 | Cerrar sesión | `POST /api/auth/logout` | Borrar tokens; ir a login |

Notas del flujo:

- Un pago **solo** se confirma por el backend (aviso SSE o consulta de la cuenta). Nunca marquen "Pagado" porque el
  usuario lo diga o porque se cerró el QR.
- Varios teléfonos pueden ver la misma cuenta **si usan el mismo usuario**: todos reciben los mismos avisos. Otro
  usuario no la ve.
- Si la app se cierra a mitad del cobro, al volver: `GET /api/bills?status=OPEN` (6.6) para encontrar la cuenta, luego
  `GET /api/bills/{id}` y reconectar el SSE.

---

## 9. Lista de comprobación antes de entregar

| # | Comprobación | Cómo |
|---|---|---|
| 1 | La dirección del backend viene de configuración | Compilar contra local y contra Railway sin cambiar código |
| 2 | *Release* de Android tiene permiso de Internet | Instalar el APK *release* y hacer login |
| 3 | Sin `http://` fuera de *debug* local | Revisar la *network security config* |
| 4 | Tokens en almacenamiento seguro; contraseña nunca guardada | Revisión de código |
| 5 | Renovación de sesión sin refresh simultáneos | Dejar la app 16 minutos y luego abrir varias pantallas a la vez: no debe mandar a login |
| 6 | Errores por `status` y `code` | Probar con los casos de validación de 4.2 |
| 7 | QR dibujado tal cual y con cuenta regresiva | Escanearlo con la app de un banco (pago real de $0.01 en staging) |
| 8 | SSE reconecta | Activar modo avión 10 s y desactivarlo: la cuenta se actualiza sola |
| 9 | Pago marcado solo por el backend | Pagar $0.01 y ver "Pagado" sin tocar nada |
| 10 | Botón de QR nuevo respeta `nextQrAvailableAt` y `429` | Pedir dos QR seguidos para la misma persona |
| 11 | Registro valida igual que el backend | Probar nombre de 81 caracteres, contraseña de 11 y correo sin dominio |
| 12 | Cambio de correo pide la contraseña actual | Cambiarlo con contraseña incorrecta: `422 INVALID_CURRENT_PASSWORD` |
| 13 | Retomar un cobro tras cerrar la app | Crear una cuenta, cerrar la app a la fuerza, abrirla: debe aparecer en cuentas abiertas |
| 14 | Un usuario no ve las cuentas de otro | Entrar con otro usuario: la lista sale vacía y abrir el `id` de la otra cuenta da `404` |

Para probar sin la app, la colección de Postman (`tests/postman`, guía 09) hace estas mismas llamadas.
