# Requerimientos de API y endpoints para el equipo de backend

> **Propósito de este documento:** Dar al equipo de backend visibilidad completa de todos los endpoints, operaciones CRUD, protocolos y ajustes que necesita el frontend de **MichiPey** (Flutter, Android primero) para conectar los 5 flujos definidos en los wireframes de alta fidelidad con el backend real.

**Fecha:** 9 de diciembre de 2026 (actualizado el 12 de diciembre de 2026 con D19–D25 del documento 03; homologado con lo implementado el 10 de diciembre de 2026; segunda actualización el mismo día: términos como bandera, sesiones por teléfono, pausa por contraseñas incorrectas y límites separados, documento 03, D11–D18)  
**Estado:** ✅ **Implementado en el backend.** Los 4 endpoints de este documento ya existen. Este documento refleja el contrato final; el detalle de qué cambió respecto a la propuesta original está en [`03-diferencias-contrato-front-back.md`](03-diferencias-contrato-front-back.md). Ante cualquier duda manda la guía 11 del backend.  
**Fuentes contrastadas:**
- Contrato actual del backend: `michi-pey-backend/docs/11-consumo-api-frontend.md`
- Diseño y esquema de base de datos del backend: `michi-pey-backend/docs/diseno-backend-2026-11-28.pdf` y `04-database-uml.md`
- Wireframes de alta fidelidad del frontend: `michi-pey-app/docs/high-fidelity-wireframes/` (Flujos `01` a `08`)

---

## Contenido

1. [Resumen ejecutivo: qué se pidió y en qué quedó](#1-resumen-ejecutivo-qué-se-pidió-y-en-qué-quedó)
2. [Arquitectura y estilo de API requeridos](#2-arquitectura-y-estilo-de-api-requeridos)
3. [Catálogo completo de endpoints (CRUD y tiempo real)](#3-catálogo-completo-de-endpoints-crud-y-tiempo-real)
4. [Especificación de los endpoints nuevos y ajustes](#4-especificación-de-los-endpoints-nuevos-y-ajustes)
5. [Detalle de integración con endpoints ya existentes](#5-detalle-de-integración-con-endpoints-ya-existentes)
6. [Mapa de pantallas (Wireframes) → Endpoints](#6-mapa-de-pantallas-wireframes--endpoints)
7. [Puntos que se confirmaron con el equipo de backend](#7-puntos-que-se-confirmaron-con-el-equipo-de-backend)

---

## 1. Resumen ejecutivo: qué se pidió y en qué quedó

El núcleo de cobros (login, renovación de tokens, creación de cuentas, generación de QR CoDi, cancelación y avisos en vivo por SSE) ya estaba cubierto por el backend.

Las brechas detectadas al cruzar los 5 flujos de wireframes con `11-consumo-api-frontend.md` estaban en **registro y gestión básica del perfil propio**, más un listado opcional. **Las cuatro quedaron implementadas el 10 de diciembre de 2026:**

| Prioridad | Endpoint | Estado | Por qué lo necesita el frontend | Impacto en base de datos |
|---|---|---|---|---|
| **Alta (bloqueante para Flujo 01)** | `POST /api/auth/register` | ✅ **Implementado** | Pantallas `1.3–1.8`: crear cuenta del negocio (nombre, correo, contraseña y aceptación de términos). | **Sin tablas nuevas:** usa `staff_user` y `privacy_consent` ya existentes. |
| **Alta (bloqueante para Flujo 05)** | `GET /api/auth/me` | ✅ **Implementado** (incluye `email`) | Pantallas `5.2` y `5.4`: hoy devuelve `{ id, displayName }`; se necesita agregar `email` para mostrar el correo actual en Configuración. | **Sin cambios de esquema:** `staff_user.email_encrypted` ya existe. |
| **Alta (bloqueante para Flujo 05)** | `PATCH /api/auth/me` | ✅ **Implementado** | Pantallas `5.3–5.5`: permitir al usuario editar únicamente su `displayName` y/o su `email`. | **Sin cambios de esquema:** actualiza `staff_user` (`display_name`, `email_encrypted`, `email_hash`, `updated_at`) y registra en `audit_log`. |
| **Baja (opcional / post-MVP)** | `GET /api/bills?status=OPEN` | ✅ **Implementado** | Recuperar una cuenta abierta si el teléfono se apaga o se reinstala la app a mitad de un cobro (`GET /api/bills/{id}` requiere conocer el `billId`). | **Sin cambios de esquema:** consulta sobre `bill` filtrando por `status = 'OPEN'` **y por el usuario que la creó**. |

---

## 2. Arquitectura y estilo de API requeridos

El frontend **no requiere cambiar la arquitectura del backend** ni introducir tecnologías nuevas: el diseño actual es exactamente el adecuado.

| Dimensión | Requerimiento del frontend | Justificación |
|---|---|---|
| **Estilo principal** | **REST sobre HTTPS + JSON (`camelCase`, UTF-8)** | Suficiente, simple y alineado al 100% con los Minimal APIs actuales de `MichiPey.Api`. No se requiere GraphQL ni gRPC. |
| **Tiempo real** | **SSE (`Server-Sent Events`, `text/event-stream`)** | El canal `GET /api/bills/{billId}/events` ya implementado cubre todas las transiciones en vivo (`SNAPSHOT`, `QR_ISSUED`, `PARTICIPANT_PAID`, `QR_EXPIRED`, `PAYMENT_FLAGGED`, `BILL_SETTLED`, `BILL_CLOSED`, `BILL_CANCELLED`; lista completa en la guía 11, §7.2). No se requieren WebSockets, SignalR ni notificaciones *push*. |
| **Autenticación** | **JWT Bearer (15 min) + Refresh Token rotativo (7 días)** | Mismo contrato de §5 de `11-consumo-api-frontend.md`. |
| **Errores** | **RFC 9457 (`application/problem+json`)** | El frontend decide mensajes de UI únicamente por `status` HTTP y `code` de negocio (nunca por `title`). |
| **Validación de cuerpos** | Estricta (`400` en campos desconocidos; `422` con el `code` del campo si falta uno) | Se mantiene igual; el frontend enviará únicamente los campos documentados en cada contrato. |
| **Cuentas por usuario** | Cada usuario solo ve y opera las cuentas que él creó; las de otro responden `404` | Decisión del 10 de diciembre de 2026, porque el registro es abierto (§7, punto 1). |
| **Regla de dinero y fechas** | Montos en `MXN` con 2 decimales; fechas ISO 8601 en UTC | El backend sigue siendo la única fuente de verdad para `paidAmount`, `pendingAmount` y reparto de centavos. |

---

## 3. Catálogo completo de endpoints (CRUD y tiempo real)

Tabla consolidada de **todas** las operaciones que consumirá la app Flutter:

| Recurso | Operación CRUD | Protocolo | Método y Ruta | JWT | Estado en backend | Flujo / Pantallas |
|---|---|---|---|---|---|---|
| **Salud** | Read | REST (texto) | `GET /health/ready` | No | ✅ Listo | Diagnóstico / verificación de entorno |
| **Auth / Registro** | **Create** | REST JSON | `POST /api/auth/register` | No | ✅ Listo | Flujo 01 (`1.3–1.8`) |
| **Auth / Sesión** | Action (Create) | REST JSON | `POST /api/auth/login` | No | ✅ Listo | Flujo 01 (`1.1–1.2`, `1.10`) |
| **Auth / Sesión** | Action (Update) | REST JSON | `POST /api/auth/refresh` | No | ✅ Listo | Renovación automática en `401` / antes de expirar |
| **Auth / Sesión** | Action (Delete) | REST JSON | `POST /api/auth/logout` | Sí | ✅ Listo | Flujo 05 (`5.6`) |
| **Perfil propio** | **Read** | REST JSON | `GET /api/auth/me` | Sí | ✅ Listo (con `email`) | Arranque de app y Flujo 05 (`5.2`) |
| **Perfil propio** | **Update** | REST JSON | `PATCH /api/auth/me` | Sí | ✅ Listo | Flujo 05 (`5.3–5.5`) |
| **Cuentas bancarias** | Read (List) | REST JSON | `GET /api/bank-accounts` | Sí | ✅ Listo | Opcional al crear cuenta (por defecto usa `isDefault: true`) |
| **Cuentas (Bills)** | **Create** | REST JSON | `POST /api/bills` | Sí | ✅ Listo | Flujo 02 (`2.5`, `2.16`) y Flujo 03 (`3.4`) |
| **Cuentas (Bills)** | **Read (Detail)** | REST JSON | `GET /api/bills/{billId}` | Sí | ✅ Listo | Respaldo al volver de segundo plano o si cae SSE |
| **Cuentas (Bills)** | **Read (List)** | REST JSON | `GET /api/bills?status=OPEN` | Sí | ✅ Listo | Arranque de app: retomar cuenta abierta tras cierre inesperado |
| **Cuentas (Bills)** | Action (Delete lógico) | REST JSON | `POST /api/bills/{billId}/cancel` | Sí | ✅ Listo | Cancelar cuenta abierta sin pagos |
| **Cuentas (Bills)** | Action (cerrar con pendientes) | REST JSON | `POST /api/bills/{billId}/close` | Sí | ✅ Listo (documento 03, D19) | Flujo 06 (`6.8–6.9`) |
| **Pagos** | Read (List) | REST JSON | `GET /api/payments/alerts` | Sí | ✅ Listo (documento 03, D20) | Flujo 06 (`6.10–6.12`) |
| **Cuentas (Bills)** | **Stream (Read live)** | **SSE** | `GET /api/bills/{billId}/events` | Sí | ✅ Listo | Flujo 02 (`2.6–2.12`) y Flujo 03 (`3.6`) |
| **QR CoDi** | **Create** (reemplaza activo) | REST JSON | `POST /api/bills/{billId}/participants/{participantId}/qr` | Sí | ✅ Listo | Flujo 02 (`2.6`, `2.10`, `2.12`) y Flujo 03 (`3.6`) |

> **Nota sobre Delete físico:** Ningún recurso del sistema requiere `DELETE` físico desde el frontend. Las sesiones se revocan vía `POST /api/auth/logout`, las cuentas se anulan vía `POST /api/bills/{billId}/cancel` y los pagos son inmutables (`D8`).

---

## 4. Especificación de los endpoints nuevos y ajustes

Esta sección ya refleja **el contrato implementado** (`camelCase`, RFC 9457, reglas LFPDPPP y esquema `michipey`). Donde la propuesta original era distinta, se indica con una nota y la diferencia correspondiente del documento 03 (D1–D10).

---

### 4.1 `POST /api/auth/register` — ✅ Implementado (Create)

**Cuándo se llama:** Al presionar `Siguiente` en la pantalla `1.7` (Términos y Condiciones aceptados) del Flujo 01.

- **Autenticación:** Sin `Authorization`.
- **Límites por minuto (separados):** login 20, registro 5 y refresh 60 por IP; `PATCH /api/auth/me` y `POST /api/auth/me/terms` 10 por usuario (documento 03, D17). Además, 5 contraseñas incorrectas desde un teléfono lo pausan 5 minutos (D13).

#### Petición (`Content-Type: application/json`)

```json
{
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx",
  "password": "MiPasswordSeguro123!",
  "acceptedTerms": true
}
```

| Campo | Tipo | Obligatorio | Regla de validación sugerida |
|---|---|---|---|
| `displayName` | texto | Sí | 1 a 80 caracteres (recortar espacios al inicio/final). Se guarda en `staff_user.display_name`. |
| `email` | texto | Sí | Formato de correo válido: sin espacios en medio, dominio con punto, máximo 254 caracteres. Se normaliza (recorte de espacios + minúsculas) antes de calcular `email_hash` y cifrar `email_encrypted`. |
| `password` | texto | Sí | **De 12 a 128 caracteres** (regla vigente del backend, confirmada el 10 de diciembre de 2026). **No acepta saltos de línea, tabuladores ni otros caracteres de control.** Espacios, símbolos, acentos y emojis sí se aceptan; no se recortan espacios y no se exigen mayúsculas, números ni símbolos. Se guarda con `Argon2id` en `staff_user.password_hash`. |
| `acceptedTerms` | booleano | Sí | Debe ser `true`. Si es `false`, rechazar con `422`. |

> **Sin `termsVersion`:** la propuesta original lo enviaba desde la app. Ya no hay versión del aviso: registrarse deja `staff_user.terms_accepted = true` con su fecha; si la app manda `termsVersion`, responde `400` por campo desconocido (documento 03, D1 y D12).

#### Respuesta exitosa (`201 Created`, encabezado `Location: /api/auth/me`)

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

> **Comportamiento esperado:** En una sola transacción inserta `staff_user` (`status = 'ACTIVE'`, `terms_accepted = true`, `terms_accepted_at = now()`), `privacy_consent` (`accepted_at = now()`, `ip_hash`) y `audit_log`. No necesita devolver tokens automáticamente porque la pantalla `1.8` (`¡Cuenta creada con éxito!`) redirige a Login (`1.10`).

#### Errores esperados (RFC 9457)

| HTTP | `code` | Cuándo |
|---|---|---|
| `400` | (ninguno) o `INVALID_REQUEST` | JSON mal formado o campos desconocidos |
| `409` | `EMAIL_ALREADY_IN_USE` | Ya existe un usuario con ese `email_hash`, activo o desactivado (documento 03, D8). La app muestra un **mensaje genérico** (D14) |
| `422` | `INVALID_EMAIL` | Formato de correo inválido o falta el correo |
| `422` | `WEAK_PASSWORD` | La contraseña tiene menos de 12 o más de 128 caracteres, o trae saltos de línea o tabuladores |
| `422` | `INVALID_TEXT` | `displayName` vacío o mayor a 80 caracteres |
| `422` | `TERMS_NOT_ACCEPTED` | `acceptedTerms` es `false` o no viene |
| `429` | (ninguno) | Más de 5 registros por minuto desde la misma IP |

---

### 4.2 `GET /api/auth/me` — ✅ Implementado (Read)

**Cuándo se llama:** Al abrir la app (verificar sesión vigente) y al abrir la pantalla `5.2 Configuración`.

- **Autenticación:** Requiere `Authorization: Bearer <accessToken>`.

#### Respuesta anterior vs. respuesta actual (`200 OK`)

**Anterior (antes del 10 de diciembre de 2026):**
```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Ana López"
}
```

**Actual (retrocompatible — solo agrega `email`):**
```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

> **Por qué hace falta:** La pantalla de Configuración (`5.2`) y la de edición de correo (`5.4`) muestran el correo actual del usuario. Como el backend ya guarda `staff_user.email_encrypted` con AES-256-GCM, solo necesita descifrarlo para el usuario autenticado propietario de la sesión.

---

### 4.3 `PATCH /api/auth/me` — ✅ Implementado (Update)

**Cuándo se llama:** Al presionar `Guardar cambios` en las pantallas `5.3 Editar nombre` o `5.4 Editar correo` del Flujo 05.

- **Autenticación:** Requiere `Authorization: Bearer <accessToken>`.
- **Alcance:** Solo permite modificar `displayName` y/o `email` del propio usuario autenticado (el `id` siempre sale del JWT, nunca del cuerpo). No permite cambiar contraseña, rol ni estatus.

#### Petición (`Content-Type: application/json`)

Se puede enviar solo el campo modificado o ambos:

Ejemplo cambiando nombre (`5.3`):
```json
{
  "displayName": "Cocina Patito CDMX"
}
```

Ejemplo cambiando correo (`5.4`), que **pide la contraseña actual** (documento 03, D3):
```json
{
  "email": "hola@cocinapatito.mx",
  "currentPassword": "MiPasswordSeguro123!"
}
```

| Campo | Tipo | Obligatorio | Regla de validación |
|---|---|---|---|
| `displayName` | texto | Opcional (al menos uno de los dos campos debe venir) | 1 a 80 caracteres tras recortar espacios. |
| `email` | texto | Opcional (al menos uno de los dos campos debe venir) | Mismas reglas que en el registro; se normaliza antes de recalcular `email_encrypted` y `email_hash`. |
| `currentPassword` | texto | Obligatorio **solo** si cambia `email` | Contraseña actual del usuario, para confirmar el cambio. No cambia la contraseña. |

#### Respuesta exitosa (`200 OK`)

Devuelve el perfil actualizado (mismo formato que `GET /api/auth/me`):

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito CDMX",
  "email": "hola@cocinapatito.mx"
}
```

> **Comportamiento en backend:** Actualiza `staff_user` (`display_name`, y si cambia el correo, `email_encrypted`, `email_hash` y `encryption_key_version`), actualiza `updated_at` y deja registro en `audit_log` (sin guardar el correo en claro en el log, respetando sección 6 del diseño backend). Al cambiar el correo, **la sesión actual sigue abierta y se revocan los `refresh_token` de los demás dispositivos** (documento 03, D4).

#### Errores esperados (RFC 9457)

| HTTP | `code` | Cuándo |
|---|---|---|
| `400` | (ninguno) o `INVALID_REQUEST` | Cuerpo vacío (sin ningún campo editable) o campo desconocido |
| `401` | (ninguno) | Token ausente, inválido o vencido |
| `403` | `TERMS_ACCEPTANCE_REQUIRED` | El usuario no ha aceptado los términos (D12) |
| `409` | `EMAIL_ALREADY_IN_USE` | El nuevo correo ya pertenece a otro usuario; mensaje genérico (D14) |
| `422` | `EMAIL_UNCHANGED` | El correo nuevo es el mismo que el actual: "La acción no es posible" (D15) |
| `422` | `INVALID_EMAIL` | Formato de correo inválido |
| `422` | `INVALID_TEXT` | `displayName` vacío o mayor a 80 caracteres |
| `422` | `INVALID_CURRENT_PASSWORD` | Cambia `email` y `currentPassword` falta o es incorrecta |
| `429` | (ninguno) | Más de 10 cambios por minuto del mismo usuario |

---

### 4.4 `GET /api/bills?status=OPEN` — ✅ Implementado

Se propuso como opcional y quedó implementado (contrato completo en la guía 11 del backend, §6.6, y en el documento 03, D7):

- **Problema que resuelve:** Si el teléfono se queda sin batería o el usuario mata la app a mitad de una mesa de 4 personas (2 ya pagaron, 2 faltan), al volver a abrir la app el frontend necesita saber qué `billId` seguía abierto para retomar el cobro sin perder los pagos recibidos.
- **Qué devuelve:** las cuentas `OPEN` **creadas por el usuario del token**, de la más nueva a la más vieja, máximo 50, con montos (`totalAmount`, `paidAmount`, `pendingAmount`) y conteos (`participantCount`, `paidCount`). `status` es obligatorio y solo acepta `OPEN` (otro valor: `400`).
- **Otro teléfono:** retomar el cobro desde otro dispositivo funciona **solo con el mismo usuario**: cada usuario ve únicamente sus cuentas (documento 03, D6). Ya no hace falta guardar el último `billId` en el teléfono.

---

## 5. Detalle de integración con endpoints ya existentes

Los endpoints de cobro documentados en `11-consumo-api-frontend.md` **no cambiaron de contrato** para soportar los wireframes `02`, `03` y `04` (salvo que cada usuario solo ve sus cuentas, documento 03, D6). Hay dos observaciones prácticas:

1. **Campo obligatorio `title` en `POST /api/bills`:**
   - El backend exige `title` (1 a 80 caracteres).
   - Los wireframes `02` y `03` piden el campo **opcional** "Mesa o referencia" (`2.4`, `2.5`, `3.2`; también aplica en `2.16–2.18`).
   - Si queda vacío, el frontend manda `"Cobro de las HH:mm"` con la hora local (documento 03, D18). Quien paga ve ese nombre en su banco.
2. **Cuenta bancaria receptora (`GET /api/bank-accounts`):**
   - El frontend no necesita mostrar selector de banco en el MVP (los wireframes entran directo a `Cobrar con CoDi` desde Home).
   - Al omitir `bankAccountId` en `POST /api/bills`, el backend ya usa automáticamente la cuenta con `isDefault: true` (§6.1). Solo se requiere asegurar que en local y Railway exista una cuenta bancaria activa marcada como `isDefault: true` (comando `seed-bank-account`; en Railway lo hace el manual 10 al instalar desde cero; todavía no se ha corrido, documento 03, sección 5).

---

## 6. Mapa de pantallas (Wireframes) → Endpoints

Referencia rápida para el equipo de backend sobre cuándo dispara cada petición la app:

| Flujo | Pantalla / Acción | Endpoint(s) |
|---|---|---|
| **Arranque de app** | Splash / validación de sesión guardada | `GET /api/auth/me` (y `POST /api/auth/refresh` si da `401`) |
| **Arranque de app** | Retomar un cobro abierto | `GET /api/bills?status=OPEN` → `GET /api/bills/{id}` + SSE |
| **01 · Login y Registro** | `1.1–1.2` Presionar `Iniciar sesión` | `POST /api/auth/login` con `X-Device-Id` y `X-Device-Name` → `GET /api/auth/me` |
| **01 · Login y Registro** | `1.7` Aceptar términos y presionar `Siguiente` | `POST /api/auth/register` |
| **02 · Cobro Equitativo** | `2.5` / `2.16` Presionar `Generar cobro` | `POST /api/bills` (`splitMethod: "EQUAL"`) → luego abre `GET /api/bills/{id}/events` (SSE) |
| **02 · Cobro Equitativo** | `2.6` Mostrar QR de Persona N / `2.10` `Generar nuevo QR` / `2.11` `Reintentar` con la misma persona (`2.12` si faltan segundos; `2.7` si Pey no crea el QR) | `POST /api/bills/{id}/participants/{participantId}/qr` |
| **02 · Cobro Equitativo** | `2.8–2.9` Pago recibido → Cuenta pagada (no existe "Validando pago": documento 03, D22) | Eventos SSE `PARTICIPANT_PAID`, `QR_EXPIRED`, `BILL_SETTLED`, `PAYMENT_FLAGGED` (respaldo: `GET /api/bills/{id}`) |
| **02 · Cobro Equitativo** | Cancelar cuenta abierta (sin pagos) | `POST /api/bills/{id}/cancel` |
| **03 · Cobro Personalizado** | `3.4` Cuenta cuadrada → `Generar cobro` | `POST /api/bills` (`splitMethod: "CUSTOM"`) → luego abre SSE + emite QR por persona |
| **04 · Pantallas `?`** | `4.1–4.5` Ayuda contextual | **Ninguno** (contenido estático local alineado a reglas §4.2 del backend) |
| **05 · Configuración** | `5.2` Abrir pantalla de Configuración | `GET /api/auth/me` (incluye `email`) |
| **05 · Configuración** | `5.3` Guardar nombre / `5.4` Guardar correo (con contraseña actual) | `PATCH /api/auth/me` |
| **05 · Configuración** | `5.6` Confirmar `Salir` (Cerrar sesión) | `POST /api/auth/logout` (cierra solo este teléfono) |
| **06 · Retomar cobros** | `6.1–6.3` Aviso en inicio, lista y detalle | `GET /api/bills?status=OPEN` → `GET /api/bills/{id}` + SSE |
| **06 · Retomar cobros** | `6.4` QR nuevo / `6.5` Cancelar sin pagos | `POST .../participants/{participantId}/qr` / `POST /api/bills/{id}/cancel` |
| **06 · Retomar cobros** | `6.8–6.9` Cerrar con pendientes | `POST /api/bills/{id}/close` (`409 BILL_HAS_NO_PAYMENTS` si nadie ha pagado) |
| **06 · Retomar cobros** | `6.10–6.12` Pagos por revisar | `GET /api/payments/alerts` al mostrar el inicio, al volver a la app y con `PAYMENT_FLAGGED` |
| **07 · Avisos de cuenta** | `7.1–7.8` Registro y cambio de correo | `POST /api/auth/register` / `PATCH /api/auth/me` (`409`, `422 EMAIL_UNCHANGED`, `422 INVALID_CURRENT_PASSWORD`) |
| **07 · Avisos de cuenta** | `7.9–7.12` Login fallido, pausa y sesión terminada | `POST /api/auth/login` (`401`, `429 LOGIN_TEMPORARILY_LOCKED`) / `POST /api/auth/refresh` (`401`) |
| **08 · Términos** | `8.1–8.8` Pantalla bloqueante | `GET /api/auth/me` (`termsAccepted`) → `POST /api/auth/me/terms`; cualquier `403 TERMS_ACCEPTANCE_REQUIRED` regresa aquí |

---

## 7. Puntos que se confirmaron con el equipo de backend

Los 4 puntos que se dejaron abiertos quedaron resueltos el 10 de diciembre de 2026:

1. **Regla de registro abierto vs. D9/D10 ("un solo negocio por instalación"):** ✅ **Resuelto:** registro **abierto**, sin código de invitación; cada registro crea un `staff_user` activo de la misma instalación. Para que un usuario nuevo no vea las cuentas de los demás, **cada usuario solo ve y opera las cuentas que él creó** (documento 03, D6).
2. **Política mínima de contraseña en `POST /api/auth/register`:** ✅ **Resuelto (10 de diciembre de 2026):** de 12 a 128 caracteres, sin saltos de línea ni tabuladores, sin otras reglas de composición y sin recortar espacios. El formulario de Flutter (`1.5`) debe validar exactamente eso antes de enviar; si no coincide, el backend responde `422 WEAK_PASSWORD`.
3. **Versión de términos (`termsVersion` / `privacy_consent.notice_version`):** ✅ **Resuelto y reemplazado (10 de diciembre de 2026):** ya no hay versión; la cuenta tiene la bandera `termsAccepted` y el backend bloquea con `403` hasta aceptarlos (documento 03, D12). La app no envía `termsVersion`.
4. **Cambio de correo en `PATCH /api/auth/me`:** ✅ **Resuelto:** ambas cosas. La sesión actual sigue viva y se revocan los `refresh_token` de los demás dispositivos. Además, cambiar el correo pide `currentPassword` (documento 03, D3 y D4).
