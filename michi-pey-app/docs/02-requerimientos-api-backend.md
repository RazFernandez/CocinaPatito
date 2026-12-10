# Requerimientos de API y endpoints para el equipo de backend

> **Propósito de este documento:** Dar al equipo de backend visibilidad completa de todos los endpoints, operaciones CRUD, protocolos y ajustes que necesita el frontend de **MichiPey** (Flutter, Android primero) para conectar los 5 flujos definidos en los wireframes de alta fidelidad con el backend real.

**Fecha:** 9 de diciembre de 2026  
**Estado:** Documento de coordinación Frontend ↔ Backend (sin código todavía)  
**Fuentes contrastadas:**
- Contrato actual del backend: `michi-pey-backend/docs/11-consumo-api-frontend.md`
- Diseño y esquema de base de datos del backend: `michi-pey-backend/docs/diseno-backend-2026-11-28.pdf` y `04-database-uml.md`
- Wireframes de alta fidelidad del frontend: `michi-pey-app/docs/high-fidelity-wireframes/` (Flujos `01` a `05`)

---

## Contenido

1. [Resumen ejecutivo: qué está listo y qué falta](#1-resumen-ejecutivo-qué-está-listo-y-qué-falta)
2. [Arquitectura y estilo de API requeridos](#2-arquitectura-y-estilo-de-api-requeridos)
3. [Catálogo completo de endpoints (CRUD y tiempo real)](#3-catálogo-completo-de-endpoints-crud-y-tiempo-real)
4. [Especificación detallada de endpoints faltantes y ajustes](#4-especificación-detallada-de-endpoints-faltantes-y-ajustes)
5. [Detalle de integración con endpoints ya existentes](#5-detalle-de-integración-con-endpoints-ya-existentes)
6. [Mapa de pantallas (Wireframes) → Endpoints](#6-mapa-de-pantallas-wireframes--endpoints)
7. [Puntos rápidos a confirmar con el equipo de backend](#7-puntos-rápidos-a-confirmar-con-el-equipo-de-backend)

---

## 1. Resumen ejecutivo: qué está listo y qué falta

La mayor parte del núcleo de cobros (login, renovación de tokens, creación de cuentas, generación de QR CoDi, cancelación y avisos en vivo por SSE) **ya está cubierta por el backend actual**.

Las únicas brechas detectadas al cruzar los 5 flujos de wireframes con `11-consumo-api-frontend.md` están concentradas en **registro y gestión básica del perfil propio**:

| Prioridad | Endpoint | Estado actual | Por qué lo necesita el frontend | Impacto en base de datos |
|---|---|---|---|---|
| **Alta (bloqueante para Flujo 01)** | `POST /api/auth/register` | **Faltante** | Pantallas `1.3–1.8`: crear cuenta del negocio (nombre, correo, contraseña y aceptación de términos). | **Sin tablas nuevas:** usa `staff_user` y `privacy_consent` ya existentes. |
| **Alta (bloqueante para Flujo 05)** | `GET /api/auth/me` | **Ajuste menor** | Pantallas `5.2` y `5.4`: hoy devuelve `{ id, displayName }`; se necesita agregar `email` para mostrar el correo actual en Configuración. | **Sin cambios de esquema:** `staff_user.email_encrypted` ya existe. |
| **Alta (bloqueante para Flujo 05)** | `PATCH /api/auth/me` | **Faltante** | Pantallas `5.3–5.5`: permitir al usuario editar únicamente su `displayName` y/o su `email`. | **Sin cambios de esquema:** actualiza `staff_user` (`display_name`, `email_encrypted`, `email_hash`, `updated_at`) y registra en `audit_log`. |
| **Baja (opcional / post-MVP)** | `GET /api/bills?status=OPEN` | **Opcional** | Recuperar una cuenta abierta si el teléfono se apaga o se reinstala la app a mitad de un cobro (hoy `GET /api/bills/{id}` requiere conocer el `billId`). | **Sin cambios de esquema:** consulta sobre `bill` filtrando por `status = 'OPEN'`. |

---

## 2. Arquitectura y estilo de API requeridos

El frontend **no requiere cambiar la arquitectura del backend** ni introducir tecnologías nuevas: el diseño actual es exactamente el adecuado.

| Dimensión | Requerimiento del frontend | Justificación |
|---|---|---|
| **Estilo principal** | **REST sobre HTTPS + JSON (`camelCase`, UTF-8)** | Suficiente, simple y alineado al 100% con los Minimal APIs actuales de `MichiPey.Api`. No se requiere GraphQL ni gRPC. |
| **Tiempo real** | **SSE (`Server-Sent Events`, `text/event-stream`)** | El canal `GET /api/bills/{billId}/events` ya implementado cubre todas las transiciones en vivo (`SNAPSHOT`, `PARTICIPANT_PAID`, `QR_EXPIRED`, `BILL_SETTLED`, `BILL_CANCELLED`). No se requieren WebSockets, SignalR ni notificaciones *push*. |
| **Autenticación** | **JWT Bearer (15 min) + Refresh Token rotativo (7 días)** | Mismo contrato de §5 de `11-consumo-api-frontend.md`. |
| **Errores** | **RFC 9457 (`application/problem+json`)** | El frontend decide mensajes de UI únicamente por `status` HTTP y `code` de negocio (nunca por `title`). |
| **Validación de cuerpos** | Estricta (`400` en campos desconocidos) | Se mantiene igual; el frontend enviará únicamente los campos documentados en cada contrato. |
| **Regla de dinero y fechas** | Montos en `MXN` con 2 decimales; fechas ISO 8601 en UTC | El backend sigue siendo la única fuente de verdad para `paidAmount`, `pendingAmount` y reparto de centavos. |

---

## 3. Catálogo completo de endpoints (CRUD y tiempo real)

Tabla consolidada de **todas** las operaciones que consumirá la app Flutter:

| Recurso | Operación CRUD | Protocolo | Método y Ruta | JWT | Estado en backend | Flujo / Pantallas |
|---|---|---|---|---|---|---|
| **Salud** | Read | REST (texto) | `GET /health/ready` | No | ✅ Listo | Diagnóstico / verificación de entorno |
| **Auth / Registro** | **Create** | REST JSON | `POST /api/auth/register` | No | 🆕 **Faltante** | Flujo 01 (`1.3–1.8`) |
| **Auth / Sesión** | Action (Create) | REST JSON | `POST /api/auth/login` | No | ✅ Listo | Flujo 01 (`1.1–1.2`, `1.10`) |
| **Auth / Sesión** | Action (Update) | REST JSON | `POST /api/auth/refresh` | No | ✅ Listo | Renovación automática en `401` / antes de expirar |
| **Auth / Sesión** | Action (Delete) | REST JSON | `POST /api/auth/logout` | Sí | ✅ Listo | Flujo 05 (`5.6`) |
| **Perfil propio** | **Read** | REST JSON | `GET /api/auth/me` | Sí | ⚠️ **Ajuste menor** (sumar `email`) | Arranque de app y Flujo 05 (`5.2`) |
| **Perfil propio** | **Update** | REST JSON | `PATCH /api/auth/me` | Sí | 🆕 **Faltante** | Flujo 05 (`5.3–5.5`) |
| **Cuentas bancarias** | Read (List) | REST JSON | `GET /api/bank-accounts` | Sí | ✅ Listo | Opcional al crear cuenta (por defecto usa `isDefault: true`) |
| **Cuentas (Bills)** | **Create** | REST JSON | `POST /api/bills` | Sí | ✅ Listo | Flujo 02 (`2.5`, `2.16`) y Flujo 03 (`3.4`) |
| **Cuentas (Bills)** | **Read (Detail)** | REST JSON | `GET /api/bills/{billId}` | Sí | ✅ Listo | Respaldo al volver de segundo plano o si cae SSE |
| **Cuentas (Bills)** | **Read (List)** | REST JSON | `GET /api/bills?status=OPEN` | Sí | 💡 **Opcional** | Retomar cuenta abierta tras cierre inesperado |
| **Cuentas (Bills)** | Action (Delete lógico) | REST JSON | `POST /api/bills/{billId}/cancel` | Sí | ✅ Listo | Cancelar cuenta abierta sin pagos |
| **Cuentas (Bills)** | **Stream (Read live)** | **SSE** | `GET /api/bills/{billId}/events` | Sí | ✅ Listo | Flujo 02 (`2.6–2.12`) y Flujo 03 (`3.6`) |
| **QR CoDi** | **Create** (reemplaza activo) | REST JSON | `POST /api/bills/{billId}/participants/{participantId}/qr` | Sí | ✅ Listo | Flujo 02 (`2.6`, `2.10`, `2.12`) y Flujo 03 (`3.6`) |

> **Nota sobre Delete físico:** Ningún recurso del sistema requiere `DELETE` físico desde el frontend. Las sesiones se revocan vía `POST /api/auth/logout`, las cuentas se anulan vía `POST /api/bills/{billId}/cancel` y los pagos son inmutables (`D8`).

---

## 4. Especificación detallada de endpoints faltantes y ajustes

Las propuestas siguientes respetan exactamente el estilo de `11-consumo-api-frontend.md` (`camelCase`, RFC 9457, reglas LFPDPPP y esquema `michipey`).

---

### 4.1 `POST /api/auth/register` — 🆕 Faltante (Create)

**Cuándo se llama:** Al presionar `Siguiente` en la pantalla `1.7` (Términos y Condiciones aceptados) del Flujo 01.

- **Autenticación:** Sin `Authorization`.
- **Rate limit sugerido:** Mismo límite que login/refresh (por ejemplo, 5 intentos por minuto por IP) para evitar abuso.

#### Petición (`Content-Type: application/json`)

```json
{
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx",
  "password": "MiPasswordSeguro123!",
  "acceptedTerms": true,
  "termsVersion": "2026-12-v1"
}
```

| Campo | Tipo | Obligatorio | Regla de validación sugerida |
|---|---|---|---|
| `displayName` | texto | Sí | 1 a 80 caracteres (recortar espacios al inicio/final). Se guarda en `staff_user.display_name`. |
| `email` | texto | Sí | Formato de correo válido, normalizado (trim + minúsculas antes de calcular `email_hash` y cifrar `email_encrypted`). |
| `password` | texto | Sí | **De 12 a 128 caracteres** (regla vigente del backend, confirmada el 10 de diciembre de 2026). No se recortan espacios y no se exigen mayúsculas, números ni símbolos: solo cuenta la longitud. Se guarda con `Argon2id` en `staff_user.password_hash`. |
| `acceptedTerms` | booleano | Sí | Debe ser `true`. Si es `false`, rechazar con `422`. |
| `termsVersion` | texto | Sí (o default en backend) | Identificador de versión del aviso/términos para insertar en `privacy_consent.notice_version`. |

#### Respuesta exitosa (`201 Created`)

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

> **Comportamiento esperado:** En una sola transacción inserta `staff_user` (`status = 'ACTIVE'`), `privacy_consent` (`notice_version`, `accepted_at = now()`, `ip_hash`) y `audit_log`. No necesita devolver tokens automáticamente porque la pantalla `1.8` (`¡Cuenta creada con éxito!`) redirige a Login (`1.10`).

#### Errores esperados (RFC 9457)

| HTTP | `code` | Cuándo |
|---|---|---|
| `400` | (ninguno) o `INVALID_REQUEST` | JSON mal formado o campos desconocidos |
| `409` | `EMAIL_ALREADY_IN_USE` | Ya existe un usuario activo con ese `email_hash` |
| `422` | `INVALID_EMAIL` | Formato de correo inválido |
| `422` | `WEAK_PASSWORD` | La contraseña tiene menos de 12 o más de 128 caracteres |
| `422` | `INVALID_TEXT` | `displayName` vacío o mayor a 80 caracteres |
| `422` | `TERMS_NOT_ACCEPTED` | `acceptedTerms` es `false` |
| `429` | (ninguno) | Demasiados intentos desde la misma IP |

---

### 4.2 `GET /api/auth/me` — ⚠️ Ajuste menor (Read)

**Cuándo se llama:** Al abrir la app (verificar sesión vigente) y al abrir la pantalla `5.2 Configuración`.

- **Autenticación:** Requiere `Authorization: Bearer <accessToken>`.

#### Respuesta actual vs. respuesta requerida (`200 OK`)

**Actual (según `11-consumo-api-frontend.md` §5.4):**
```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Ana López"
}
```

**Requerida (retrocompatible — solo agrega `email`):**
```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito",
  "email": "caja@cocinapatito.mx"
}
```

> **Por qué hace falta:** La pantalla de Configuración (`5.2`) y la de edición de correo (`5.4`) muestran el correo actual del usuario. Como el backend ya guarda `staff_user.email_encrypted` con AES-256-GCM, solo necesita descifrarlo para el usuario autenticado propietario de la sesión.

---

### 4.3 `PATCH /api/auth/me` — 🆕 Faltante (Update)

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

Ejemplo cambiando correo (`5.4`):
```json
{
  "email": "hola@cocinapatito.mx"
}
```

| Campo | Tipo | Obligatorio | Regla de validación |
|---|---|---|---|
| `displayName` | texto | Opcional (al menos uno de los dos campos debe venir) | 1 a 80 caracteres tras recortar espacios. |
| `email` | texto | Opcional (al menos uno de los dos campos debe venir) | Formato de correo válido; normalizar antes de recalcular `email_encrypted` y `email_hash`. |

#### Respuesta exitosa (`200 OK`)

Devuelve el perfil actualizado (mismo formato que `GET /api/auth/me`):

```json
{
  "id": "0193f1c2-7c1e-7d3a-9a51-2b6f0c4e8d11",
  "displayName": "Cocina Patito CDMX",
  "email": "hola@cocinapatito.mx"
}
```

> **Comportamiento esperado en backend:** Actualiza `staff_user` (`display_name`, y si cambia el correo, `email_encrypted`, `email_hash` y `encryption_key_version`), actualiza `updated_at` y deja registro en `audit_log` (sin guardar el correo en claro en el log, respetando sección 6 del diseño backend).

#### Errores esperados (RFC 9457)

| HTTP | `code` | Cuándo |
|---|---|---|
| `400` | (ninguno) o `INVALID_REQUEST` | Cuerpo vacío (sin ningún campo editable) o campo desconocido |
| `401` | (ninguno) | Token ausente, inválido o vencido |
| `409` | `EMAIL_ALREADY_IN_USE` | El nuevo correo ya pertenece a otro usuario |
| `422` | `INVALID_EMAIL` | Formato de correo inválido |
| `422` | `INVALID_TEXT` | `displayName` vacío o mayor a 80 caracteres |

---

### 4.4 `GET /api/bills?status=OPEN` — 💡 Opcional (Post-MVP)

No bloquea los wireframes actuales, pero conviene considerarlo si el equipo tiene margen:

- **Problema que resuelve:** Si el teléfono se queda sin batería o el usuario mata la app a mitad de una mesa de 4 personas (2 ya pagaron, 2 faltan), al volver a abrir la app el frontend necesita saber qué `billId` seguía abierto para retomar el cobro sin perder los pagos recibidos.
- **Alternativa sin este endpoint:** El frontend puede guardar temporalmente el último `billId` activo en el dispositivo y consultar `GET /api/bills/{billId}` al arrancar; sin embargo, si el cobro se retoma desde otro teléfono del mismo negocio (§8 de `11-consumo-api-frontend.md`), un listado `GET /api/bills?status=OPEN` permitiría verlo en cualquier dispositivo.

---

## 5. Detalle de integración con endpoints ya existentes

Los 11 endpoints documentados en `11-consumo-api-frontend.md` **no necesitan cambios** para soportar los wireframes `02`, `03` y `04`, con dos observaciones prácticas de contrato:

1. **Campo obligatorio `title` en `POST /api/bills`:**
   - El backend exige `title` (1 a 80 caracteres).
   - En los wireframes `02` y `03` el flujo prioriza velocidad y no pide capturar un nombre de mesa obligatorio en pantalla.
   - **Solución sin tocar el backend:** El frontend generará automáticamente un título descriptivo breve (por ejemplo, `"Cuenta 14:28 · 4 personas"`) al enviar `POST /api/bills`. Si más adelante quieren agregar un campo opcional de mesa/referencia en UI, ya encaja directo.
2. **Cuenta bancaria receptora (`GET /api/bank-accounts`):**
   - El frontend no necesita mostrar selector de banco en el MVP (los wireframes entran directo a `Cobrar con CoDi` desde Home).
   - Al omitir `bankAccountId` en `POST /api/bills`, el backend ya usa automáticamente la cuenta con `isDefault: true` (§6.1). Solo se requiere asegurar que en local y Railway exista una cuenta bancaria activa marcada como `isDefault: true`.

---

## 6. Mapa de pantallas (Wireframes) → Endpoints

Referencia rápida para el equipo de backend sobre cuándo dispara cada petición la app:

| Flujo | Pantalla / Acción | Endpoint(s) |
|---|---|---|
| **Arranque de app** | Splash / validación de sesión guardada | `GET /api/auth/me` (y `POST /api/auth/refresh` si da `401`) |
| **01 · Login y Registro** | `1.1–1.2` Presionar `Iniciar sesión` | `POST /api/auth/login` |
| **01 · Login y Registro** | `1.7` Aceptar términos y presionar `Siguiente` | `POST /api/auth/register` *(🆕 faltante)* |
| **02 · Cobro Equitativo** | `2.5` / `2.16` Presionar `Generar cobro` | `POST /api/bills` (`splitMethod: "EQUAL"`) → luego abre `GET /api/bills/{id}/events` (SSE) |
| **02 · Cobro Equitativo** | `2.6` Mostrar QR de Persona N / `2.10` `Regenerar QR` / `2.11` `Reintentar` | `POST /api/bills/{id}/participants/{participantId}/qr` |
| **02 · Cobro Equitativo** | `2.7–2.9` Validando pago → Pago recibido → Cuenta cerrada | Eventos SSE `PARTICIPANT_PAID`, `QR_EXPIRED`, `BILL_SETTLED`, `PAYMENT_FLAGGED` (respaldo: `GET /api/bills/{id}`) |
| **02 · Cobro Equitativo** | Cancelar cuenta abierta (sin pagos) | `POST /api/bills/{id}/cancel` |
| **03 · Cobro Personalizado** | `3.4` Cuenta cuadrada → `Generar cobro` | `POST /api/bills` (`splitMethod: "CUSTOM"`) → luego abre SSE + emite QR por persona |
| **04 · Pantallas `?`** | `4.1–4.5` Ayuda contextual | **Ninguno** (contenido estático local alineado a reglas §4.2 del backend) |
| **05 · Configuración** | `5.2` Abrir pantalla de Configuración | `GET /api/auth/me` *(⚠️ requiere incluir `email`)* |
| **05 · Configuración** | `5.3` Guardar nombre / `5.4` Guardar correo | `PATCH /api/auth/me` *(🆕 faltante)* |
| **05 · Configuración** | `5.6` Confirmar `Salir` (Cerrar sesión) | `POST /api/auth/logout` |

---

## 7. Puntos rápidos a confirmar con el equipo de backend

Antes de implementar las 3 brechas en el backend, conviene alinear estos 4 detalles cortos:

1. **Regla de registro abierto vs. D9/D10 ("un solo negocio por instalación"):** En el diseño original del backend el personal se creaba desde `bootstrap.sh` / semilla. Con `POST /api/auth/register` en la app, ¿cualquier registro crea un nuevo `staff_user` activo vinculado a la misma instalación del negocio, o quieren alguna validación/código de invitación?
2. **Política mínima de contraseña en `POST /api/auth/register`:** ✅ **Resuelto (10 de diciembre de 2026):** de 12 a 128 caracteres, sin otras reglas de composición y sin recortar espacios. El formulario de Flutter (`1.5`) debe validar exactamente eso antes de enviar; si no coincide, el backend responde `422 WEAK_PASSWORD`.
3. **Versión de términos (`termsVersion` / `privacy_consent.notice_version`):** Definir qué cadena inicial enviará el frontend (ejemplo: `"2026-12-v1"`) o si el backend asigna su versión vigente por defecto.
4. **Cambio de correo en `PATCH /api/auth/me`:** Confirmar si al cambiar el correo electrónico la sesión actual sigue viva con el mismo JWT/refresh token (recomendado para no sacar al usuario de golpe) o si el backend prefiere revocar los demás `refresh_token` activos de otros dispositivos.
