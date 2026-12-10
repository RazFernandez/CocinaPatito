# Diferencias entre el contrato pedido por el frontend y el backend implementado

**Fecha:** 10 de diciembre de 2026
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
- Hay **10 diferencias de contrato**. Siete piden un cambio en la app; las otras tres solo confirman o precisan
  comportamiento.
- Hay **1 riesgo** que conviene decidir entre ambos equipos (el límite de intentos se cuenta por IP).
- Hay **1 paso de operación** en Railway (la cuenta bancaria predeterminada).

| # | Tema | Propuesta original (02) | Backend | ¿Cambia la app? | Pantalla |
|---|---|---|---|---|---|
| D1 | `termsVersion` en el registro | La app lo envía | No existe; si llega, `400` | **Sí** | `1.7` |
| D2 | Reglas de contraseña | Mínimo 8 sugerido | 12 a 128, sin saltos de línea ni tabuladores | **Sí** (ya corregido en el 02) | `1.5` |
| D3 | Cambiar correo | Solo `email` | Pide también `currentPassword` | **Sí** | `5.4` |
| D4 | Sesiones al cambiar correo | Pregunta abierta | Sigue la actual; se cierran las demás | **Sí** (mensaje) | `5.4` |
| D5 | Campos faltantes en el cuerpo | `400` | `422` del campo | **Sí** (manejo de errores) | `1.3–1.7`, `5.3–5.4` |
| D6 | Quién ve cada cuenta | Todo el negocio | Solo el usuario que la creó | **Sí** | Cobro, retomar |
| D7 | `GET /api/bills?status=OPEN` | Opcional, sin formato | Hecho, con formato fijo | **Sí** (si lo usan) | Arranque |
| D8 | Correo repetido | Solo contra usuarios activos | Contra cualquier usuario, aunque esté desactivado | No | `1.3` |
| D9 | Normalización de texto y correo | Recortar y minúsculas | Igual, con más reglas | No (validar igual) | `1.3–1.4`, `5.3–5.4` |
| D10 | Respuesta del registro | `201` con perfil | `201` con perfil y `Location` | No | `1.8` |

---

## 2. Endpoints: estado real

| Método y ruta | Propuesta original (02) | Backend hoy |
|---|---|---|
| `POST /api/auth/register` | 🆕 Faltante | ✅ Hecho |
| `GET /api/auth/me` con `email` | ⚠️ Ajuste | ✅ Hecho (el correo se lee de la base y se descifra) |
| `PATCH /api/auth/me` | 🆕 Faltante | ✅ Hecho |
| `GET /api/bills?status=OPEN` | 💡 Opcional | ✅ Hecho |
| Los otros 10 (`health`, `login`, `refresh`, `logout`, `bank-accounts`, cuentas, QR, cancelar, SSE) | ✅ Listos | ✅ Sin cambio de contrato, **salvo** la regla de dueño de D6 |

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
| El correo nuevo es igual al actual | `200`, sin cambios |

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
| `POST /api/bills/{billId}/cancel` | `404 BILL_NOT_FOUND` |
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

**Qué hace la app:** nada distinto; el mensaje "Ese correo ya está registrado" sirve para ambos casos.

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

## 4. Riesgo a decidir: límite de intentos por IP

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
Si no existe, crear una cuenta sin `bankAccountId` falla. Hay que confirmar que ya se corrió en cada entorno de Railway.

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
