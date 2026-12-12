# Diferencias entre el contrato pedido por el frontend y el backend implementado

**Fecha:** 10 de diciembre de 2026 · **Actualización:** 10 de diciembre de 2026 (segunda), diferencias D11–D18:
sesiones por teléfono, pausa por contraseñas incorrectas, términos como bandera, mensajes genéricos de correo y
nuevos límites por minuto · **Actualización:** 12 de diciembre de 2026, diferencias D19–D25: cerrar cobros con
pendientes, pagos por revisar, reintento de un pago que no pasó y correcciones a los flujos 01 a 08
**Compara:**
- Lo que pidió el frontend: [`02-requerimientos-api-backend.md`](02-requerimientos-api-backend.md) (9 de diciembre de 2026)
- Lo que hace el backend: el código de `michi-pey-backend` y su guía `michi-pey-backend/docs/11-consumo-api-frontend.md`

**Para qué sirve:** revisar uno por uno los puntos en que el backend quedó distinto a la propuesta del documento 02,
para decidir qué ajusta el frontend y qué, si acaso, se vuelve a discutir con el backend.

> La fuente de verdad del contrato es la guía 11 del backend. Este documento registra en qué se apartó lo
> implementado de la **propuesta original** del documento 02. El 10 de diciembre de 2026 los documentos 01, 02 y el
> sistema de diseño se homologaron con lo implementado (sección 6), así que hoy ya coinciden; las diferencias D1–D10
> se conservan para saber qué cambió y por qué.

---

## Contenido

1. [Resumen](#1-resumen)
2. [Endpoints: estado real](#2-endpoints-estado-real)
3. [Diferencias en detalle](#3-diferencias-en-detalle)
4. [Riesgo a decidir: límite de intentos por IP](#4-riesgo-a-decidir-límite-de-intentos-por-ip)
5. [Pendiente de operación](#5-pendiente-de-operación)
6. [Homologación de los documentos del frontend](#6-homologación-de-los-documentos-del-frontend)
7. [Lista de verificación para el frontend](#7-lista-de-verificación-para-el-frontend)

---

## 1. Resumen

- Los **4 endpoints** que pedía el documento 02 ya existen en el backend, incluido el listado que se marcó como opcional.
- Hay **25 diferencias**. D1–D10 vienen de comparar con el documento 02; D11–D18 son cambios que el backend hizo el
  10 de diciembre de 2026 (segunda actualización); D19–D25 son las decisiones aprobadas por el equipo el 12 de
  diciembre de 2026 para que pantallas y backend digan lo mismo. La app las adopta todas: **el backend manda y la app
  se adapta**.
- El **riesgo** del límite compartido por IP (sección 4) quedó **resuelto** con D17.
- **Railway todavía no está configurado** (12 de diciembre de 2026): se instala desde cero con el manual 10 (sección 5).

| # | Tema | Propuesta original (02) | Backend | ¿Cambia la app? | Pantalla |
|---|---|---|---|---|---|
| D1 | `termsVersion` en el registro | La app lo envía | No existe; si llega, `400`. Ya no hay versión: ver D12 | **Sí** | `1.7` |
| D2 | Reglas de contraseña | Mínimo 8 sugerido | 12 a 128, sin saltos de línea ni tabuladores | **Sí** (ya corregido en el 02) | `1.5` |
| D3 | Cambiar correo | Solo `email` | Pide también `currentPassword` | **Sí** | `5.4` |
| D4 | Sesiones al cambiar correo | Pregunta abierta | Sigue la actual; se cierran las demás | **Sí** (mensaje) | `5.4` |
| D5 | Campos faltantes en el cuerpo | `400` | `422` del campo | **Sí** (manejo de errores) | `1.3–1.7`, `5.3–5.4` |
| D6 | Quién ve cada cuenta | Todo el negocio | Solo el usuario que la creó | **Sí** | Cobro, retomar |
| D7 | `GET /api/bills?status=OPEN` | Opcional, sin formato | Hecho, con formato fijo | **Sí** (si lo usan) | Arranque |
| D8 | Correo repetido | Solo contra usuarios activos | Contra cualquier usuario, aunque esté desactivado | No (mensaje en D14) | `1.3` |
| D9 | Normalización de texto y correo | Recortar y minúsculas | Igual, con más reglas | No (validar igual) | `1.3–1.4`, `5.3–5.4` |
| D10 | Respuesta del registro | `201` con perfil | `201` con perfil y `Location` | No | `1.8` |
| D11 | Teléfono en el login | Solo correo y contraseña | Además `X-Device-Id` y `X-Device-Name` (ASCII) | **Sí** | `1.10` |
| D12 | Términos | Versión `2026-11` en el registro | Bandera `termsAccepted`; sin aceptar, `403` en todo | **Sí** | Flujo `08` |
| D13 | Contraseñas incorrectas | `429` por IP sin `code` | `429 LOGIN_TEMPORARILY_LOCKED` solo en ese teléfono, 5 min | **Sí** | `7.9–7.11` |
| D14 | Mensaje de correo repetido | "Ese correo ya está registrado" | Mismo `409`; la app muestra un mensaje genérico | **Sí** | `7.1–7.4`, `7.7` |
| D15 | Cambiar al mismo correo | No previsto | `422 EMAIL_UNCHANGED` | **Sí** | `7.6` |
| D16 | Sesiones | Una sesión por usuario | Una sesión por teléfono; logout cierra solo esa | **Sí** (mensajes) | `7.12` |
| D17 | Límites por minuto | 5 por IP, compartido | Login 20, registro 5, refresh 60 por IP; perfil 10 por usuario | **Sí** (manejo de `429`) | Todas |
| D18 | Nombre del cobro | Sin campo en pantalla | `title` sigue obligatorio (1 a 80) | **Sí** | `2.4–2.5`, `2.16–2.18`, `3.2`, flujo `06` |
| D19 | Cobro con pendientes | Solo cancelar (sin pagos) | `POST /api/bills/{id}/close`: queda `CLOSED` | **Sí** | `6.8`, `6.9` |
| D20 | Pagos que no coinciden | Solo el aviso `PAYMENT_FLAGGED` | Además `GET /api/payments/alerts` con el detalle | **Sí** | `6.10–6.12` |
| D21 | Pago que no pasó | `2.11` y `2.12` hablaban de personas distintas | Reintento de **la misma persona**; no existe aviso de pago rechazado | **Sí** | `2.6`, `2.11`, `2.12`, `4.5` |
| D22 | "Validando pago…" | Pantalla `2.7` | No existe ese estado. `2.7` ahora es "No se creó el QR" | **Sí** | `2.7` |
| D23 | Cuenta bancaria | El registro pedía el nombre del negocio | Una sola cuenta bancaria para todos; el nombre es el de la persona o su caja | **Sí** (textos) | `1.3`, `5.2–5.3` |
| D24 | Contraseña olvidada | No previsto | Solo un comando de administración; sin pantalla ni ruta | **Sí** (texto) | `1.1`, flujo `07` |
| D25 | Términos y logotipo en el QR | Textos distintos en 01 y 08; logo de Pey sobre el QR | Un solo texto; QR sin logotipo | **Sí** | `1.6–1.7`, `2.6`, `7.1`, `8.4` |

---

## 2. Endpoints: estado real

| Método y ruta | Propuesta original (02) | Backend hoy |
|---|---|---|
| `POST /api/auth/register` | 🆕 Faltante | ✅ Hecho |
| `GET /api/auth/me` con `email` | ⚠️ Ajuste | ✅ Hecho (el correo se lee de la base y se descifra) |
| `PATCH /api/auth/me` | 🆕 Faltante | ✅ Hecho |
| `GET /api/bills?status=OPEN` | 💡 Opcional | ✅ Hecho |
| `POST /api/auth/me/terms` | — (no se pidió) | ✅ Nuevo: aceptar términos (D12) |
| `POST /api/bills/{billId}/close` | — (no se pidió) | ✅ Nuevo: cerrar con pendientes (D19) |
| `GET /api/payments/alerts` | — (no se pidió) | ✅ Nuevo: pagos por revisar (D20) |
| Los otros 10 (`health`, `login`, `refresh`, `logout`, `bank-accounts`, cuentas, QR, cancelar, SSE) | ✅ Listos | ✅ Sin cambio de cuerpo, **salvo** la regla de dueño de D6; login con encabezados nuevos (D11, D13), y todos con el bloqueo de términos (D12) |

---

## 3. Diferencias en detalle

### D1. El registro no acepta `termsVersion`

**Propuesta original (documento 02, 4.1):** la app envía `"termsVersion": "2026-12-v1"`, "obligatorio (o default en backend)".

**Backend:** el cuerpo acepta solo `displayName`, `email`, `password` y `acceptedTerms`. La versión del aviso de privacidad
la pone el backend (hoy **`2026-11`**) y la guarda en `privacy_consent.notice_version`. Como el backend rechaza campos
desconocidos, **enviar `termsVersion` da `400`**.

**Por qué así:** la versión que el usuario aceptó tiene que ser la que el backend tiene vigente. Si la manda la app, una
versión vieja de la app podría registrar que el usuario aceptó un aviso que ya no aplica.

**Qué hace la app:**
- No enviar `termsVersion`.
- Mostrar en la pantalla `1.7` el aviso versión `2026-11`. Si el aviso cambia, el backend cambia la constante y la app
  actualiza el texto.

Petición correcta:

```json
{
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx",
  "password": "una-contraseña-larga",
  "acceptedTerms": true
}
```

---

### D2. Contraseña de 12 a 128 caracteres, sin saltos de línea ni tabuladores

**Propuesta original (documento 02):** sugería mínimo 8.

**Backend:**
- De 12 a 128 caracteres.
- **No acepta saltos de línea, tabuladores ni otros caracteres de control** (regla agregada el 10 de diciembre de
  2026). En el teléfono casi siempre llegan al pegar la contraseña desde otra app.
- Sí acepta espacios, símbolos, acentos y emojis.
- No pide mayúsculas, números ni símbolos.
- **No recorta espacios**: `"  abc..."` cuenta los espacios.
- Si no cumple: `422 WEAK_PASSWORD`.

**Qué hace la app:**
- Validar lo mismo en la pantalla `1.5` antes de enviar, y no recortar el texto de la contraseña.
- Usar un campo de una sola línea (`TextField` con `maxLines: 1`, que es el valor por defecto con `obscureText`).
- Si el usuario pega texto con salto de línea, mostrar "La contraseña no puede tener saltos de línea ni tabuladores"
  en vez de quitarlos sin avisar: si la app los quita y el usuario guardó la contraseña con ellos en otro lado, no
  podrá entrar.

---

### D3. Cambiar el correo pide la contraseña actual

**Propuesta original (documento 02, 4.3):** el cambio de correo envía solo `{ "email": "..." }`.

**Backend:** si el cuerpo trae `email`, también debe traer **`currentPassword`**:

```json
{ "email": "hola@cocinapatito.mx", "currentPassword": "una-contraseña-larga" }
```

| Caso | Respuesta |
|---|---|
| Falta `currentPassword` o es incorrecta | `422 INVALID_CURRENT_PASSWORD` |
| Solo cambia el nombre | No hace falta `currentPassword` |
| El correo nuevo es igual al actual | `422 EMAIL_UNCHANGED` (cambió el mismo día: D15) |

**Por qué así:** el correo es el usuario del login. Sin la contraseña, alguien con el teléfono desbloqueado y la sesión
abierta podría cambiar el correo y quedarse con la cuenta. Los intentos con contraseña incorrecta quedan en la
bitácora (`audit_log`).

**Qué hace la app:**
- Agregar un campo de contraseña en la pantalla `5.4 Editar correo`.
- Con `422 INVALID_CURRENT_PASSWORD`, mostrar "La contraseña no es correcta" en ese campo.
- `currentPassword` **no** cambia la contraseña: no hay endpoint para cambiar contraseña.

---

### D4. Al cambiar el correo se cierran las otras sesiones

**Propuesta original (documento 02, 7, punto 4):** lo dejaba como pregunta y recomendaba no sacar al usuario.

**Backend:**
- La sesión del teléfono que hizo el cambio **sigue abierta**: su access token y su refresh token siguen sirviendo.
- Las sesiones del mismo usuario en **otros teléfonos se cierran**: su próximo refresh da `401 INVALID_REFRESH_TOKEN`.
- Desde ese momento el login es con el correo nuevo.

**Por qué así:** si el cambio de correo es porque alguien más conocía la cuenta, cerrar las otras sesiones lo saca.

**Qué hace la app:**
- En `5.4`, después de guardar, avisar: "Se cerró la sesión en tus otros dispositivos".
- En los otros teléfonos, el `401` del refresh ya lleva a login, como cualquier sesión vencida.

---

### D5. Un campo que falta da `422`, no `400`

**Documento 02:** `400` solo para JSON mal formado y campos desconocidos; no dice qué pasa si falta un campo.

**Backend:**

| Situación | Respuesta |
|---|---|
| JSON mal formado | `400` |
| Campo que no existe en el contrato (por ejemplo `termsVersion`, `status`) | `400` |
| `PATCH /api/auth/me` con `{}` | `400` |
| Falta un campo de texto (por ejemplo, sin `email`) | `422` con el `code` de ese campo (`INVALID_EMAIL`, `INVALID_TEXT`, `WEAK_PASSWORD`) |
| Falta `acceptedTerms` | Se toma como `false`: `422 TERMS_NOT_ACCEPTED` |

**Qué hace la app:** decidir mensajes por `code` y no suponer que un formulario incompleto siempre da `400`.

---

### D6. Cada usuario solo ve y opera sus propias cuentas

**Propuesta original (documento 02, 4.4):** proponía el listado para retomar un cobro "desde otro teléfono **del mismo negocio**".

**Backend (decisión del 10 de diciembre de 2026):** cada usuario solo ve las cuentas que **él creó**. Con la cuenta de
otro usuario, la API responde exactamente igual que si no existiera:

| Acción sobre la cuenta de otro usuario | Respuesta |
|---|---|
| `GET /api/bills/{billId}` | `404` sin `code` |
| `GET /api/bills/{billId}/events` (SSE) | `404` antes de abrir el flujo |
| `POST /api/bills/{billId}/participants/{participantId}/qr` | `404 BILL_NOT_FOUND` |
| `POST /api/bills/{billId}/cancel` y `/close` | `404 BILL_NOT_FOUND` |
| `GET /api/bills?status=OPEN` | No aparece en la lista |

**Por qué así:** el registro quedó abierto (cualquier persona con la app crea un usuario). Sin esta regla, cualquier
usuario nuevo vería y podría cancelar las cuentas de los demás.

**Qué hace la app:**
- Retomar un cobro desde otro teléfono funciona **solo si se entra con el mismo usuario**.
- Si dos cajeros cobran en paralelo, cada uno ve solo sus mesas.
- Tratar un `404` en estas rutas como "La cuenta no existe" y volver a Home.

---

### D7. El listado de cuentas abiertas ya existe, con formato fijo

**Propuesta original (documento 02, 4.4):** opcional, sin formato de respuesta.

**Backend:** `GET /api/bills?status=OPEN` devuelve las cuentas **abiertas del usuario del token**, de la más nueva a la
más vieja, **máximo 50**:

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

- `status` es **obligatorio** y solo acepta `OPEN`. Sin él o con otro valor: `400`.
- Sin cuentas abiertas: `[]`.
- Es un resumen: no trae personas ni QR. Para eso, `GET /api/bills/{billId}`.

**Qué hace la app:** al arrancar con sesión válida, llamar al listado; si hay cuentas, ofrecer "Retomar cobro", abrir
la cuenta con su `id` y reconectar el SSE. Ya no hace falta guardar el último `billId` en el teléfono.

---

### D8. Un correo usado no se puede reutilizar, aunque el usuario esté desactivado

**Propuesta original (documento 02, 4.1):** `409 EMAIL_ALREADY_IN_USE` si "ya existe un usuario **activo**" con ese correo.

**Backend:** el correo es único entre **todos** los usuarios, activos o no. Un correo de un usuario desactivado también
da `409 EMAIL_ALREADY_IN_USE`, en el registro y al cambiar el correo.

**Qué hace la app:** nada distinto en la lógica; el texto que se muestra es el genérico de D14.

---

### D9. Reglas de texto y correo, con detalle

Coinciden con el documento 02 en lo principal; estas son las reglas exactas para que el formulario valide igual:

| Campo | Regla del backend | Error |
|---|---|---|
| `displayName` | Se recortan espacios al inicio y al final; de 1 a 80 caracteres; sin caracteres de control (saltos de línea, tabuladores) | `422 INVALID_TEXT` |
| `email` | Se recortan espacios; sin espacios en medio; formato válido; el dominio lleva punto (`a@b` no sirve); máximo 254 caracteres | `422 INVALID_EMAIL` |
| `email` (guardado) | Se guarda en minúsculas: `Caja@Ejemplo.MX` queda `caja@ejemplo.mx` | — |
| `email` (login) | No distingue mayúsculas: se puede entrar con `CAJA@ejemplo.mx` | — |

**Qué hace la app:** mostrar el correo como lo devuelve la API (en minúsculas), no como lo escribió el usuario.

---

### D10. Respuesta del registro

Coincide con el documento 02: `201` con `{ id, displayName, email }` y **sin tokens**. El backend además manda el
encabezado `Location: /api/auth/me`, que la app puede ignorar. Después del registro, la app manda a login (`1.8` →
`1.10`), como ya estaba previsto.

---

### D11. El login manda el teléfono

**Backend:** `POST /api/auth/login` lee dos encabezados (guía 11, 5.8):

| Encabezado | Qué manda la app |
|---|---|
| `X-Device-Id` | UUID aleatorio creado **una vez** al primer arranque y guardado en `flutter_secure_storage`. No es la MAC, el IMEI ni el Android ID |
| `X-Device-Name` | Modelo y sistema, por ejemplo `Samsung SM-A546E - Android 14` (de `device_info_plus`), hasta 100 caracteres **solo ASCII imprimible** |

**Qué hace la app:**
- Mandar los dos en **cada** login, con el mismo `X-Device-Id` siempre.
- Quitar acentos y símbolos del nombre antes de enviarlo: un encabezado con `ñ`, `·` o emojis da `400` antes de llegar
  a la lógica del backend.
- Sin `X-Device-Id`, el backend usa la IP como "teléfono": funciona, pero la pausa de D13 la compartiría todo el Wi-Fi.

---

### D12. Términos como bandera, con bloqueo hasta aceptarlos

**Antes:** el backend guardaba la versión `2026-11` del aviso en `privacy_consent.notice_version`.

**Backend ahora:** `staff_user.terms_accepted` (booleano) y `terms_accepted_at`. Ya no hay versión.
- `GET /api/auth/me` devuelve `termsAccepted`.
- `POST /api/auth/me/terms` con `{ "accepted": true }` la pone en `true` (`200` con el perfil). `false` da
  `422 TERMS_NOT_ACCEPTED`.
- Mientras sea `false`, todo lo demás (salvo `GET /me`, aceptar términos, refresh y logout) responde
  `403 TERMS_ACCEPTANCE_REQUIRED`.
- El registro desde la app ya la deja en `true`. Los usuarios creados por el administrador empiezan en `false`.

**Qué hace la app:** después de cada login y al arrancar con sesión, `GET /api/auth/me`. Con `termsAccepted: false`,
solo la pantalla "Antes de continuar" del flujo 08; con un `403 TERMS_ACCEPTANCE_REQUIRED` en cualquier momento,
regresar ahí. Opcional, no implementado: un endpoint de administración para pedir aceptarlos de nuevo.

---

### D13. Pausa por contraseñas incorrectas, solo en ese teléfono

**Backend:**
- 5 contraseñas incorrectas para un correo desde el mismo `X-Device-Id` en 15 minutos → ese teléfono espera 5 minutos.
- 20 desde cualquier teléfono → los inicios de sesión nuevos de ese correo esperan 5 minutos.
- Respuesta: `429 LOGIN_TEMPORARILY_LOCKED` con `retryAfterSeconds` y el encabezado `Retry-After`.
- **Nunca cierra sesiones abiertas** ni bloquea la cuenta.

**Qué hace la app:** pantalla `7.10`: "Pausamos los intentos en este teléfono", cuenta regresiva con
`retryAfterSeconds` y botón inactivo hasta cero (`7.11`). No mostrar "intentos restantes": daría pistas a quien
adivina.

---

### D14. Mensajes genéricos cuando el correo ya tiene cuenta

**Backend:** sin cambio: `409 EMAIL_ALREADY_IN_USE` al registrarse o cambiar el correo.

**Qué hace la app:** no confirmar que el correo existe (práctica común contra la enumeración de cuentas):

| Momento | Texto |
|---|---|
| Registro (`7.3`) | "No pudimos crear tu cuenta con este correo. Si ya tienes una cuenta, inicia sesión; si no, revisa el correo o usa otro" con "Ir a iniciar sesión" y "Usar otro correo" |
| Cambio de correo (`7.7`) | "No pudimos cambiar tu correo. Revisa que esté bien escrito o usa otro" |

Límite honesto: sin verificación por correo, el `409` en sí se distingue de un `201`, así que quien automatice
peticiones puede saber si un correo existe. El límite de 5 registros por minuto por IP lo frena; ocultarlo del todo
requiere enviar correos de verificación, fuera del alcance actual.

---

### D15. Cambiar al mismo correo

**Backend:** si el correo nuevo es igual al actual (sin importar mayúsculas ni espacios), `422 EMAIL_UNCHANGED`, antes
de revisar la contraseña.

**Qué hace la app:** validarlo antes de enviar y, si llega el `422`, mostrar "La acción no es posible: ese ya es tu
correo actual" (`7.6`).

---

### D16. Una sesión por teléfono

**Backend:** cada login abre la sesión de ese teléfono (el `sid` del JWT ya no cambia al renovar).

| Evento | Qué pasa |
|---|---|
| Login nuevo en el **mismo** teléfono | Reemplaza la sesión anterior de ese teléfono |
| Logout | Cierra solo la sesión de ese teléfono |
| Cambio de correo | Sigue la sesión actual; se cierran las de los otros teléfonos (D4) |
| Refresh cerrado por lo anterior | Solo `401 INVALID_REFRESH_TOKEN`; no cierra nada más |
| Reuso de un refresh que **ya se renovó** | Se cierran **todas** las sesiones del usuario (posible robo) |

**Qué hace la app:** con `401 INVALID_REFRESH_TOKEN`, borrar tokens y mostrar `7.12` ("Tu sesión en este teléfono
terminó"). Seguir con el refresh de un solo vuelo (DF6).

---

### D17. Límites por minuto separados

**Backend:** cada ruta tiene su propio límite; al pasarlo, `429` **sin** `code`:

| Ruta | Límite |
|---|---|
| `POST /api/auth/login` | 20 por minuto por IP |
| `POST /api/auth/register` | 5 por minuto por IP |
| `POST /api/auth/refresh` | 60 por minuto por IP |
| `PATCH /api/auth/me` y `POST /api/auth/me/terms` | 10 por minuto por usuario |

**Qué hace la app:** distinguir el `429` **con** `code` (`LOGIN_TEMPORARILY_LOCKED`, `QR_REQUESTED_TOO_SOON`) del
`429` **sin** `code` ("Demasiadas solicitudes, intenta en un minuto"). Un `429` en el refresh sigue sin ser sesión
vencida.

---

### D18. Nombre del cobro

**Backend:** sin cambio: `title` es obligatorio, de 1 a 80 caracteres.

**Qué hace la app:** en la pantalla del total agregar el campo opcional "Mesa o referencia" (flujo 06, `6.7`). Si queda vacío, la app
manda `Cobro de las HH:mm` con la hora local. Así la lista de cobros pendientes (`6.2`) muestra algo reconocible y
nunca un `id`.

El campo está dibujado en `2.4`, `2.5`, `2.16` a `2.18` y `3.2`. Quien paga ve ese nombre en su banco, por ejemplo "Mesa 4 (2/4)"; no debe llevar datos personales.

---

### D19. Cerrar un cobro con pendientes

**Antes:** un cobro con pagos no se podía cancelar ni terminar si alguien pagaba en efectivo o se iba; se quedaba
abierto para siempre.

**Backend:** `POST /api/bills/{billId}/close`, sin cuerpo → `204`. La cuenta queda `CLOSED`, con `closedAt`, y conserva
lo cobrado y lo que faltó. No se puede reabrir. Sin pagos responde `409 BILL_HAS_NO_PAYMENTS`. Contrato en la guía 11,
§6.7; por SSE llega `BILL_CLOSED` y se cierra el flujo.

**Qué hace la app:**
- Sin pagos, mostrar solo "Cancelar cobro" (`6.5`). Con al menos un pago, solo "Cerrar cobro" (`6.8`).
- Pedir confirmación con el monto que falta y después mostrar `6.9`.
- Agregar `CLOSED` y `closedAt` al modelo de la cuenta.

---

### D20. Pagos por revisar

**Backend:** `GET /api/payments/alerts` devuelve los pagos de menos, de más, repetidos o de cobros cancelados o
cerrados, de las cuentas del usuario, de los últimos 7 días (guía 11, §6.8).

**Qué hace la app:**
- Pedirla al mostrar el inicio, al volver de segundo plano y al recibir `PAYMENT_FLAGGED`. Si trae algo, mostrar el
  aviso `6.10` y la lista `6.11`; un pago incompleto durante el cobro es `6.12`.
- "Ya lo revisé" guarda el `id` del aviso **en el teléfono**; el backend no tiene ruta para marcarlo. Borren los `id`
  guardados que tengan más de 7 días.
- Decir "Revísalo en tu banco". Ni la app ni el backend devuelven dinero.
- Un motivo desconocido se muestra como "Pago por revisar".

---

### D21. Un pago que no pasó se reintenta con la misma persona

**Backend:** Pey **no avisa** de pagos rechazados, así que no hay evento ni estado de "pago fallido". El reintento usa el
mismo `POST /api/bills/{id}/participants/{participantId}/qr` (guía 11, §6.4).

**Qué hace la app:**

| Paso | Pantalla | Detalle |
|---|---|---|
| 1 | `2.6` o `4.5` | El personal toca "¿No pasó el pago?" |
| 2 | `2.11` | "El pago no se completó", con "Reintentar con Persona 1" y "Seguir esperando" |
| 3 | — | "Reintentar" pide el QR de **esa** persona. Si Pey dice que el anterior sí se pagó: `409 PARTICIPANT_ALREADY_PAID` → recargar y mostrar "Pagado" |
| 4 | `2.12` | Solo si faltan segundos para pedir otro (`429 QR_REQUESTED_TOO_SOON`): cuenta regresiva de **esa misma persona** |

Pey tampoco puede anular un código. No escribir "el código anterior ya no sirve"; escribir "usa solo el código nuevo".

---

### D22. No existe "Validando pago…"

**Backend:** no sabe que alguien está pagando hasta que Pey lo confirma; pasa de pendiente a pagado sin un paso
intermedio.

**Qué hace la app:** quitar ese estado. La pantalla del QR dice "Esperando pago…". La pantalla `2.7` cambió de
significado: ahora es **"No se creó el QR"**, para `502 PEY_REJECTED` y `503 PEY_UNAVAILABLE`, con "Intentar de nuevo".

---

### D23. Una sola cuenta bancaria para todos

**Backend:** todos los usuarios cobran a la cuenta bancaria predeterminada del servidor.

**Qué hace la app:** sin selector de banco ni captura de CLABE. El registro y la configuración piden "Tu nombre o el de
tu caja", no el nombre de un negocio. No existen tipos de usuario ni roles.

---

### D24. Contraseña olvidada

**Backend:** sin ruta. Quien administra MichiPey pone una contraseña nueva con un comando, que además cierra todas las
sesiones de esa cuenta (guía 11, §5.10).

**Qué hace la app:** no incluir "Olvidé mi contraseña". Texto de ayuda: "¿Olvidaste tu contraseña? Pide una nueva a
quien administra MichiPey".

---

### D25. Un solo texto de términos y QR sin logotipo

**Qué hace la app:**
- Guardar **una sola vez** el texto de la guía 11, §5.9, y usarlo en `1.6`, `1.7`, `7.1` y el flujo `08`. La frase
  "sin comisiones" quedó **confirmada** por el equipo el 12 de diciembre de 2026. Falta aprobar el texto legal completo.
- Dibujar el QR sin logotipo encima: puede impedir que el banco lo lea.

---

## 4. Riesgo a decidir: límite de intentos por IP

> **Resuelto el 10 de diciembre de 2026 (D17).** Los límites ya no se comparten; queda el texto original como
> registro.

**Backend:** registro, login, refresh y `PATCH /api/auth/me` **comparten** un límite de **5 peticiones por minuto por
IP**. Al pasarlo responden `429` sin `code`.

**El riesgo:** la IP que ve el servidor es la pública. Los teléfonos de un restaurante conectados al mismo Wi-Fi salen
con la **misma IP**, así que comparten esas 5 peticiones por minuto. Ejemplo: 3 cajeros abren la app al mismo tiempo
(3 refresh) y uno se equivoca dos veces de contraseña (2 login): el siguiente refresh de cualquiera da `429`.

**Qué hace la app en cualquier caso:**
- Un `429` en el **refresh no significa sesión vencida**: no borrar tokens ni mandar a login; reintentar después de
  unos segundos (si llega el encabezado `Retry-After`, esperar ese tiempo).
- Renovar el token poco antes de que venza, no en cada arranque, para gastar menos intentos.

**A decidir entre ambos equipos:** si 5 por minuto por IP es suficiente para el uso real o si conviene separar el
límite del refresh del de login y registro. Es un cambio del backend; no se ha hecho.

---

## 5. Pendiente de operación

**Propuesta original (documento 02, 5, punto 2):** pide que en local y en Railway exista una cuenta bancaria activa marcada como
predeterminada (`isDefault: true`).

**Backend:** se crea con el comando `seed-bank-account` descrito en `michi-pey-backend/docs/10-despliegue-railway.md`.
Si no existe, crear una cuenta sin `bankAccountId` falla con `404 BANK_ACCOUNT_NOT_FOUND`.

**Estado al 12 de diciembre de 2026:** no se ha corrido nada en Railway. Todo se crea desde cero con el manual 10: su
parte 7 prepara la base y registra la cuenta bancaria predeterminada y el primer usuario en un solo paso. Hasta
entonces, la app se prueba contra el ambiente local (guía 11, §1).

---

## 6. Homologación de los documentos del frontend

El 10 de diciembre de 2026 se corrigieron los documentos de `michi-pey-app/docs/` para que no contradigan lo
implementado ni entre sí:

| Documento | Qué se corrigió |
|---|---|
| `02-requerimientos-api-backend.md` | Estado de los 4 endpoints (implementados); sin `termsVersion` (D1); contraseña (D2); `currentPassword` y `422 INVALID_CURRENT_PASSWORD` (D3); sesiones al cambiar correo (D4); `422` por campo faltante (D5); cuentas por usuario (D6); listado (D7); `409` con cualquier usuario (D8); reglas del correo (D9); `Location` (D10); mapa de pantallas; puntos 1–4 de la sección 7 marcados como resueltos |
| `01-decisiones-tecnicas-frontend.md` | Tabla de alineación (registro y perfil ya existen; cuentas por usuario); 14 endpoints; modelos JSON nuevos; retomar cobro; rango D1–D32; el documento de arquitectura futuro pasa a llamarse `05-arquitectura-frontend.md` (el 02 ya existe); punto 8 de la sección 7 resuelto |
| `michi-pey-design.md` | Sin notificaciones *push* (solo QR CoDi); el pago lo confirma el backend por SSE, no "el webhook"; carpetas reales de wireframes (`low-fidelity-wireframes/` y `high-fidelity-wireframes/`) y nombre real de la carpeta `michi-pey-app/`; versiones de `google_fonts` y `flutter_svg` alineadas con DF2 y DF3 |
| `04-instrucciones-agente-frontend.md` | Ya no remite a partes desactualizadas |

Segunda actualización, 10 de diciembre de 2026 (D11–D18):

| Documento | Qué se corrigió |
|---|---|
| `high-fidelity-wireframes/` | Nuevos flujos `06` (retomar cobros pendientes), `07` (avisos de cuenta y pausa en el teléfono) y `08` (aceptar términos), en PNG y PDF con sus decisiones de diseño |
| `01-decisiones-tecnicas-frontend.md` | `device_info_plus` e identificador de instalación (D11) |
| `02-requerimientos-api-backend.md` | Términos como bandera (D12); límites (D17); mensajes de correo (D14, D15) |
| `04-instrucciones-agente-frontend.md` | Reglas nuevas y flujos 01 a 08 |
| `michi-pey-design.md` | Lista de wireframes 01 a 08 |

Tercera actualización, 12 de diciembre de 2026 (D19–D25). **Se corrigieron también los flujos originales 01 a 05**, en PNG
y PDF; si tienen copias descargadas, reemplácenlas:

| Flujo | Pantallas corregidas |
|---|---|
| `01` | `1.2` un solo mensaje de error; `1.3` nombre o caja; `1.5` 12 caracteres o más; `1.6–1.8` términos únicos y botón "Crear cuenta" |
| `02` | `2.4–2.5` campo "Mesa o referencia"; `2.6` sin logotipo y con "¿No pasó el pago?"; `2.7` "No se creó el QR"; `2.10` "Generar nuevo QR"; `2.11` y `2.12` reintento de la misma persona; `2.16–2.18` campo "Mesa o referencia" |
| `03` | `3.2` campo "Mesa o referencia"; `3.6` QR sin logotipo |
| `04` | `4.5` con "¿No pasó el pago?" |
| `05` | `5.2–5.6` etiqueta "Nombre" y "Contraseña actual" en `5.4` |
| `06` | Nuevas: `6.8` cerrar con pendientes, `6.9` cobro cerrado, `6.10` aviso en el inicio, `6.11` pagos por revisar, `6.12` pago incompleto. Textos de `6.3–6.7` |
| `07` y `08` | Texto único de términos |

Los documentos 01, 02, 04 y `michi-pey-design.md` se actualizaron igual.

---

## 7. Lista de verificación para el frontend

| # | Qué revisar | Cómo probarlo |
|---|---|---|
| 1 | El registro no envía `termsVersion` | Registrar un usuario: `201` |
| 2 | El formulario pide de 12 a 128 caracteres, sin saltos de línea ni tabuladores | Probar con 11 caracteres y pegando una contraseña con salto de línea: no deja enviar |
| 3 | La pantalla `5.4` pide la contraseña actual | Cambiar el correo con contraseña incorrecta: mensaje en el campo |
| 4 | Tras cambiar el correo, otro teléfono del mismo usuario vuelve a login | Abrir sesión en dos teléfonos, cambiar el correo en uno |
| 5 | Un `422` por campo faltante se muestra junto al campo | Enviar el registro sin correo |
| 6 | Un `429` en el refresh no cierra la sesión | Forzar 6 logins seguidos desde la misma red y abrir la app |
| 7 | Al arrancar se ofrecen las cuentas abiertas | Crear una cuenta, cerrar la app a la fuerza, abrirla |
| 8 | Otro usuario no ve la cuenta | Entrar con otro usuario: lista vacía; abrir el `id` da "La cuenta no existe" |
| 9 | El correo se muestra en minúsculas | Registrar con mayúsculas y abrir Configuración |
| 10 | El login manda `X-Device-Id` (siempre el mismo) y `X-Device-Name` sin acentos | Revisar el log de red de dos logins |
| 11 | La pausa es solo de este teléfono | 5 contraseñas incorrectas: cuenta regresiva; en otro teléfono el mismo correo entra |
| 12 | Términos bloquean todo | Usuario creado con `seed-staff`: tras el login solo se ve la pantalla del flujo 08 |
| 13 | Correo repetido con mensaje genérico | Registrar un correo que ya existe: texto de D14 |
| 14 | Mismo correo | Cambiar el correo al actual: "La acción no es posible" |
| 15 | Logout no cierra el otro teléfono | Sesión en dos teléfonos, cerrar en uno: el otro sigue |
| 16 | Cancelar o cerrar según los pagos | Sin pagos solo "Cancelar cobro"; con uno, solo "Cerrar cobro" |
| 17 | Reintento de la misma persona | "¿No pasó el pago?" con Persona 1: `2.11` y `2.12` dicen Persona 1; Persona 2 puede pedir su QR sin esperar |
| 18 | Pagos por revisar | Sin avisos no aparece `6.10`; "Ya lo revisé" lo oculta en ese teléfono |
| 19 | Sin "Validando pago…", sin logotipo sobre el QR y sin ningún `id` en pantalla | Revisión visual |
| 20 | Mismo texto de términos | Comparar `1.6`, `7.1` y `8.4` |
