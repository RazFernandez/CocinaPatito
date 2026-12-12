# Arquitectura del frontend de MichiPey

**Fecha:** 12 de diciembre de 2026
**Para:** quien programa la app Flutter y su agente de IA.
**Alcance:** carpetas, capas, red, sesión, estado, navegación, tema y pruebas de `michi-pey-app`.

> Este documento dice **dónde va cada cosa y cómo se comunica**. No trae código de la app. El contrato con el backend
> sigue siendo la [guía 11](../../michi-pey-backend/docs/11-consumo-api-frontend.md): si algo aquí la contradice, manda
> la guía 11. Las librerías son las del [documento 01](01-decisiones-tecnicas-frontend.md) y ninguna más.

## Contenido

1. [Decisiones de arquitectura (AF1–AF14)](#1-decisiones-de-arquitectura-af1af14)
2. [Capas](#2-capas)
3. [Carpetas](#3-carpetas)
4. [Arranque y configuración](#4-arranque-y-configuración)
5. [Red](#5-red)
6. [Modelos JSON](#6-modelos-json)
7. [Sesión y navegación](#7-sesión-y-navegación)
8. [Estado con Riverpod](#8-estado-con-riverpod)
9. [Cobro en vivo](#9-cobro-en-vivo)
10. [Dinero, hora y textos](#10-dinero-hora-y-textos)
11. [Tema: forui con la identidad de MichiPey](#11-tema-forui-con-la-identidad-de-michipey)
12. [Almacenamiento y seguridad en Android](#12-almacenamiento-y-seguridad-en-android)
13. [Mapa de pantallas](#13-mapa-de-pantallas)
14. [Pruebas](#14-pruebas)
15. [Orden de construcción](#15-orden-de-construcción)
16. [Puntos por decidir](#16-puntos-por-decidir)

---

## 1. Decisiones de arquitectura (AF1–AF14)

| # | Decisión | Por qué |
|---|---|---|
| **AF1** | Carpetas por función (`features/`) y, dentro de cada una, tres capas: `data`, `state`, `ui` | Cada flujo se encuentra en un solo lugar |
| **AF2** | El backend es la única fuente de verdad. La app no guarda cuentas ni calcula pagado, pendiente o estados | Guía 11, §3 y §8 |
| **AF3** | Una sola clase habla HTTP (`ApiClient`). Ninguna pantalla importa `package:http` | Sesión, errores y tiempos de espera se resuelven una vez |
| **AF4** | La renovación de sesión es de un solo vuelo y **un refresh token que pudo llegar al backend nunca se envía otra vez** | Repetirlo cierra las sesiones del usuario en todos sus teléfonos (5.4) |
| **AF5** | Lo que crea o cambia datos (`POST`, `PATCH`) **no se reintenta solo**. Si no se sabe si llegó, primero se consulta | `POST /api/bills` no es idempotente: repetirlo duplica el cobro (5.5) |
| **AF6** | Pedir un QR espera hasta 60 s y no se cancela al salir de la pantalla | El backend puede tardar cerca de 46 s; cortarlo antes puede dejar en Pey un código que nadie registró (5.2) |
| **AF7** | Una sola conexión en vivo por cuenta, compartida por el detalle y el QR | Menos conexiones; las dos pantallas muestran lo mismo |
| **AF8** | La pantalla del QR **deduce** qué mostrar de la cuenta y la hora; no guarda un "paso actual" | Evita mostrar un QR de alguien que ya pagó (9.3) |
| **AF9** | Las cuentas regresivas usan la hora del servidor, no la del teléfono | Un teléfono con la hora mal mostraría un QR vigente como vencido (10.2) |
| **AF10** | Dinero en centavos enteros en toda la app | Documento 01, DF12 |
| **AF11** | La navegación según la sesión se decide en un solo lugar: el `redirect` de `go_router` | Documento 01, DF8 |
| **AF12** | Sin reintentos automáticos de Riverpod | Riverpod 3 repite solo, hasta 10 veces, lo que falla; chocaría con AF4, AF5 y los límites por minuto |
| **AF13** | Los textos se eligen por `status` y `code`, en un solo archivo | Guía 11, §4 |
| **AF14** | Todo dato de un usuario se borra de la memoria al terminar su sesión | El siguiente usuario del mismo teléfono no debe ver nada del anterior |

---

## 2. Capas

```mermaid
flowchart TD
    UI["ui · pantallas y widgets"] --> ST["state · Notifiers de Riverpod"]
    ST --> DA["data · un repositorio por función"]
    DA --> NET["core/network · ApiClient y BillEventsClient"]
    NET --> BE["Backend MichiPey"]
    ST --> CORE["core · dinero, hora, textos, almacenamiento"]
    UI --> CONST["constants · colores, fuentes, íconos"]
```

| Capa | Hace | No hace |
|---|---|---|
| `ui` | Pinta un estado y avisa lo que tocó la persona | Pedir datos, decidir reglas, leer `status` HTTP |
| `state` | Guarda el estado de una pantalla o de la app, aplica reglas y llama al repositorio | Conocer widgets, `BuildContext` o JSON |
| `data` | Convierte una llamada en un modelo: un método por endpoint | Guardar estado, elegir textos, navegar |
| `core` | Piezas compartidas sin pantalla | Importar algo de `features/` |

**Regla de dependencias:** las flechas solo van hacia abajo. Una función no importa el `state` ni el `ui` de otra; si dos
necesitan lo mismo, sube a `core/`. Excepciones aceptadas: cualquiera puede leer la sesión (`features/auth/state`);
`home` lee las listas de `bills` y `alerts`, y la pantalla del QR lee `alerts` (9.3).

`core` avisa sin importar a nadie: `ApiClient` y `TokenRefresher` publican "sesión terminada" y "faltan los términos" en
un `Stream` propio, y `sessionProvider` lo escucha.

---

## 3. Carpetas

`lib/constants/` conserva los tres archivos que exige el sistema de diseño
([`michi-pey-design.md`](michi-pey-design.md), §4).

```text
michi-pey-app/
├── assets/
│   ├── svg/                          # michipey_logo.svg y demás SVG
│   └── fonts/                        # .ttf de las 4 familias y sus licencias OFL
├── lib/
│   ├── main.dart                     # Arranque: configuración, fuentes, ProviderScope
│   ├── constants/
│   │   ├── color_scheme.dart         # MichiColors, MichiStatusColors, MichiTheme
│   │   ├── fonts.dart                # MichiFonts
│   │   └── icons.dart                # MichiIcons (rutas de SVG)
│   ├── app/
│   │   ├── michi_app.dart            # MaterialApp.router + FTheme
│   │   ├── michi_forui_theme.dart    # MichiColors y MichiFonts → FThemeData (sección 11)
│   │   ├── router.dart               # GoRouter y redirect
│   │   └── routes.dart               # Nombres y rutas como constantes
│   ├── core/
│   │   ├── config/app_config.dart    # Lee y valida API_BASE_URL
│   │   ├── network/
│   │   │   ├── api_client.dart       # REST: encabezados, 401, errores, tiempos
│   │   │   ├── token_refresher.dart  # Renovación de un solo vuelo
│   │   │   ├── api_failure.dart      # Errores tipados (5.3)
│   │   │   ├── bill_events_client.dart  # Abre el flujo SSE
│   │   │   └── sse_parser.dart       # Texto → avisos
│   │   ├── storage/secure_store.dart # Único que usa flutter_secure_storage
│   │   ├── device/device_identity.dart  # X-Device-Id y X-Device-Name
│   │   ├── time/server_clock.dart    # Hora del servidor
│   │   ├── time/date_texts.dart      # "Hoy · 14:28"
│   │   ├── money/centavos.dart       # Tipo, conversión, formato, reparto y mínimos
│   │   ├── text/error_texts.dart     # code → mensaje en español
│   │   ├── text/terms_text.dart      # Texto único de los términos
│   │   └── widgets/                  # Componentes usados por dos o más funciones
│   └── features/
│       ├── auth/                     # Flujos 01, 07 (login y registro) y 08
│       ├── home/                     # 2.1, 5.1, 6.1 y 6.10
│       ├── new_bill/                 # 2.2–2.5, 2.13–2.18 y 3.1–3.5
│       ├── bills/                    # 2.6–2.12, 3.6 y 6.2–6.9
│       ├── alerts/                   # 6.11 y 6.12
│       ├── settings/                 # Flujo 05 y 7.5–7.8
│       └── help/                     # Flujo 04
├── test/                             # Misma estructura que lib/
└── pubspec.yaml · pubspec.lock       # Los dos van en el repositorio
```

Cada función se ve igual. Ejemplo con `bills`:

```text
features/bills/
├── data/    bills_repository.dart · bill_models.dart · bill_models.g.dart
├── state/   open_bills_notifier.dart · bill_live_notifier.dart · charge_notifier.dart · charge_view.dart
└── ui/      open_bills_screen.dart · bill_detail_screen.dart · charge_screen.dart · widgets/
```

| Convención | Regla |
|---|---|
| Código | Identificadores en inglés; textos de pantalla en español |
| Archivos | `snake_case.dart`; una clase pública principal por archivo |
| Importaciones | Siempre `package:michi_pey/...`; nunca `../../` entre funciones |
| Material | `package:material_ui/material_ui.dart`, no `package:flutter/material.dart` (obsoleto) |
| Generados | Los `*.g.dart` van en el repositorio y se regeneran al cambiar un modelo |

`michi-pey-lib/` queda sin uso: la app es un solo paquete. No la dividan hasta que exista un segundo consumidor.

---

## 4. Arranque y configuración

`main.dart`, en este orden:

1. Iniciar Flutter y el estilo de las barras del sistema (diseño, §8).
2. Leer `API_BASE_URL`. Si falta, termina en `/` o usa `http://` fuera de *debug*, la app **no arranca** y dice qué
   falta.
3. Apagar la descarga de fuentes (`GoogleFonts.config.allowRuntimeFetching = false`): las 4 familias van en
   `assets/fonts/`, con sus nombres originales, y la app se ve bien sin red.
4. Registrar las licencias OFL de las fuentes.
5. Abrir `ProviderScope` con los reintentos automáticos apagados (AF12) y mostrar `MichiApp`.

```bash
# Emulador contra el backend local
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:48080
```

Las demás direcciones están en la guía 11, §1. No hay ningún secreto en la compilación: la app no tiene llaves.

---

## 5. Red

### 5.1 Dos clientes

| Cliente | Para | Comparte |
|---|---|---|
| `ApiClient` | Los endpoints que responden y terminan | Un solo `http.Client` para toda la app, cerrado con `ref.onDispose` |
| `BillEventsClient` | `GET /api/bills/{billId}/events` | La misma sesión y el mismo `TokenRefresher` |

`ApiClient` agrega `Authorization` y `Content-Type`, aplica el tiempo de espera, convierte los errores y, con un `401`
sin `code`, renueva y repite **una** vez. Repetir después de un `401` es seguro: el backend rechazó la petición antes de
hacer algo. Registro, login y refresh van sin `Authorization` y sin renovación.

### 5.2 Tiempos de espera

| Llamada | Límite | Al cumplirse |
|---|---|---|
| Cualquier consulta (`GET`) | 15 s | Se cancela la petición (`AbortableRequest` de `package:http`); error con "Reintentar" |
| `POST .../qr` | **60 s** | No se cancela antes ni al salir de la pantalla. Luego se consulta la cuenta (5.5) |
| `POST /api/auth/refresh` | 15 s | Resultado incierto (5.4) |
| Los demás `POST` y `PATCH` | 20 s | Resultado incierto (5.5) |
| Abrir el flujo en vivo | 15 s hasta los encabezados | Reconectar (9.2) |
| Flujo en vivo abierto | 45 s sin recibir nada | Cerrar y reconectar (9.2) |

Por qué 60 s para el QR: antes de crear otro código, el backend le pregunta a Pey si el anterior ya se pagó (hasta dos
intentos de 15 s) y después lo crea (15 s más): unos 46 s en el peor caso. Pey no puede anular un código creado.
`Future.timeout` por sí solo no cancela la petición; para cancelar de verdad se usa el `abortTrigger`.

### 5.3 Errores tipados

Todo lo que sale mal llega a `state` como un `ApiFailure`. Es una clase sellada: el `switch` obliga a cubrir los casos.

| Tipo | Cuándo | Trae |
|---|---|---|
| `NotSent` | La conexión nunca se abrió: sin red, sin DNS o conexión rechazada | — |
| `Uncertain` | Se envió, pero no llegó una respuesta que se entienda: tiempo agotado, conexión cortada, o un `5xx` sin `code` (del proxy, no del backend) | — |
| `Problem` | El backend respondió un error | `status`, `code` (puede faltar), `retryAfter`, `traceId` |
| `BadResponse` | `200` con un cuerpo que no se pudo leer | — |

- El cuerpo de un error puede no ser JSON (por ejemplo, una página del proxy). Leerlo nunca debe lanzar otro error.
- `retryAfter` sale de `retryAfterSeconds` o del encabezado `Retry-After`, el que venga.
- Nombres de encabezados: compárenlos sin distinguir mayúsculas.
- Ante la duda entre `NotSent` y `Uncertain`, es `Uncertain`.

Qué hace cada `code`:

| Dónde se atiende | Casos |
|---|---|
| **`ApiClient`**, igual en toda la app | `401` sin `code` → renovar y repetir · `401 INVALID_REFRESH_TOKEN` → terminar sesión (`7.12`) · `403 TERMS_ACCEPTANCE_REQUIRED` → términos (`8.6`) |
| **`state`**, cambia lo que se ve | `404` sin `code`, `BILL_NOT_FOUND` · `PARTICIPANT_NOT_FOUND` · `BILL_NOT_OPEN` · `BILL_HAS_PAYMENTS` · `BILL_HAS_NO_PAYMENTS` · `PARTICIPANT_ALREADY_PAID` · `QR_REQUESTED_TOO_SOON` · `LOGIN_TEMPORARILY_LOCKED` · `PEY_REJECTED` · `PEY_UNAVAILABLE` · `PEY_NOT_CONFIGURED` |
| **Campo del formulario** | `INVALID_AMOUNT` · `SHARE_BELOW_MINIMUM` · `SHARES_DO_NOT_MATCH_TOTAL` · `INVALID_TEXT` · `INVALID_EMAIL` · `WEAK_PASSWORD` · `INVALID_CURRENT_PASSWORD` · `EMAIL_UNCHANGED` |
| **Aviso en la pantalla** | `INVALID_CREDENTIALS` · `EMAIL_ALREADY_IN_USE` (mensaje genérico) · `429` sin `code` · `INTERNAL_ERROR` con su `traceId` |
| **Error de programación**: mensaje general y corregir la app | `INVALID_REQUEST` · `INVALID_SPLIT_INPUT` · `UNSUPPORTED_CURRENCY` · `INVALID_PARTICIPANT_COUNT` · `TERMS_NOT_ACCEPTED` |

Excepción de la primera fila: `CONCURRENT_UPDATE` (`409`) lo repite `ApiClient` una vez, porque el backend deshizo el
cambio. Un `code` desconocido se trata por su `status`.

### 5.4 Renovar la sesión

`TokenRefresher` es el único que envía un refresh token.

1. Antes de cada petición, si al access token le queda menos de 1 minuto (hora del servidor), renueva primero.
2. Si llega un `401` sin `code`, compara: si el token guardado **ya no es** el que usó la petición, otra ya renovó; solo
   repite con el nuevo.
3. Si ya hay una renovación en curso, todas esperan ese mismo resultado.
4. Antes de enviar, guarda la marca `refresh_in_flight`.
5. Con `200`, guarda los dos tokens nuevos, borra la marca y **después** deja seguir a las que esperaban.

| Resultado | Qué significa | Qué hacer |
|---|---|---|
| `200` | Tokens nuevos | Seguir |
| `401 INVALID_REFRESH_TOKEN` | Sesión cerrada | Borrar tokens e ir a login (`7.12`) |
| `429` | No se procesó | Borrar la marca y conservar los tokens; reintentar al pasar `retryAfter` |
| `NotSent` | No salió del teléfono | Borrar la marca y conservar los tokens; mostrar sin conexión |
| `500 INTERNAL_ERROR` | El backend deshizo el cambio | Igual que `NotSent` |
| **`Uncertain`** | Pudo haberse procesado | **No volver a enviar ese token.** Borrar los tokens e ir a login (`7.12`) |

**Por qué tan estricto.** Cada refresh token sirve una vez. Si el backend lo procesó y la respuesta se perdió, repetirlo
parece un robo y cierra la sesión en **todos** los teléfonos del usuario. Volver a entrar en este teléfono es el menor
de los dos males: el cobro no se pierde y se retoma en `6.1`. El equipo decidió el 12 de
diciembre de 2026 no cambiar esto en el backend.

Si la app arranca y encuentra la marca `refresh_in_flight`, la cerraron a media renovación: es el caso `Uncertain`.

### 5.5 Qué hacer cuando no se sabe si llegó

| Llamada | Con `NotSent` | Con `Uncertain` |
|---|---|---|
| `POST /api/bills` | "Reintentar" | Pedir `GET /api/bills?status=OPEN` y buscar una cuenta con el mismo `title`, `totalAmount` y número de personas, creada desde que se envió. Si está, abrirla. Si no, ofrecer "Reintentar" |
| `POST .../qr` | `2.7` | Pedir la cuenta. Si la persona tiene `activeQr`, mostrarlo; si ya pagó, `2.8`; si no, `2.7` |
| `POST .../cancel` y `.../close` | "Reintentar" | Pedir la cuenta y mostrar su estado real |
| `POST /api/auth/register` | "Reintentar" | "No supimos si tu cuenta se creó. Intenta iniciar sesión" |
| `PATCH /api/auth/me` | "Reintentar" | Pedir `GET /api/auth/me` y mostrar lo guardado |
| `POST /api/auth/me/terms` | `8.8` | `8.8`: repetir no duplica nada |
| `POST /api/auth/login` | "Reintentar" | "Reintentar": otro login en este teléfono reemplaza al anterior |
| `POST /api/auth/logout` | Borrar los tokens e ir a login | Igual |

Mientras una de estas llamadas está en curso, su botón queda inactivo. Es la primera defensa contra un doble toque.

---

## 6. Modelos JSON

Con `json_serializable`, en el `data/` de cada función.

| Modelo | Función | De dónde sale (guía 11) |
|---|---|---|
| `AuthTokens` | auth | 5.2 y 5.3 |
| `Profile` | auth | 5.4: `id`, `displayName`, `email`, `termsAccepted` |
| `LoginRequest`, `RefreshRequest`, `RegisterRequest`, `AcceptTermsRequest` | auth | 5.2, 5.3, 5.6 y 5.9 |
| `UpdateProfileRequest` | settings | 5.7 |
| `CreateBillRequest`, `ParticipantRequest` | new_bill | 6.2 |
| `Bill`, `Participant`, `ActiveQr` | bills | 6.2 y 6.4 |
| `BillSummary` | bills | 6.6 |
| `BillEvent` | bills | 7.1: `change` y `bill` |
| `PaymentAlert` | alerts | 6.8 |

| Regla | Detalle |
|---|---|
| Lo que se **envía** es estricto | Solo los campos del contrato y sin nulos (`includeIfNull: false`): un campo de más es un `400` |
| Lo que se **recibe** es tolerante | Un campo nuevo se ignora |
| Valores de lista | `status`, `splitMethod`, `change` y `reason` son `enum` con un valor `unknown`. Un `reason` desconocido se muestra como "Pago por revisar" |
| Montos | Convertidor a `Centavos` (10.1). Ningún modelo expone `double` |
| Fechas | `DateTime` en UTC |
| Peticiones y respuestas | Clases separadas: las peticiones solo tienen `toJson`; las respuestas, solo `fromJson` |

`GET /api/bank-accounts` no lleva modelo ni pantalla: la app no lo necesita (guía 11, §6.1). Tampoco manda
`bankAccountId`, `currencyCode` ni `label`.

---

## 7. Sesión y navegación

### 7.1 Estados de la sesión

```mermaid
stateDiagram-v2
    [*] --> Loading
    Loading --> SignedOut: sin tokens o sesión terminada
    Loading --> Offline: sin respuesta del servidor
    Offline --> Loading: Reintentar
    Loading --> TermsPending: termsAccepted = false
    Loading --> SignedIn: termsAccepted = true
    SignedOut --> Loading: login correcto, pedir /me
    TermsPending --> SignedIn: términos aceptados
    SignedIn --> TermsPending: 403 TERMS_ACCEPTANCE_REQUIRED
    SignedIn --> SignedOut: logout o sesión terminada
    TermsPending --> SignedOut: logout o sesión terminada
```

`SignedOut` lleva un motivo opcional: `expired` muestra `7.12`; sin motivo, `1.1`. `Offline` **conserva los tokens**:
no tener red no es haber perdido la sesión.

**Cerrar sesión:** esperar una renovación en curso, llamar a `POST /api/auth/logout`, borrar los tokens aunque falle y
pasar a `SignedOut`. El identificador del teléfono se conserva.

### 7.2 Rutas

| Ruta | Pantalla | Sesión |
|---|---|---|
| `/splash` | Logo mientras se comprueba la sesión; "Sin conexión" con "Reintentar" | `Loading`, `Offline` |
| `/login` | Login, pausa y sesión terminada | `SignedOut` |
| `/register` | Registro en 4 pasos, dentro de una sola ruta | `SignedOut` |
| `/terms` | Aceptar términos | `TermsPending` |
| `/home` | Inicio | `SignedIn` |
| `/home/new-bill` | Cuántas personas | `SignedIn` |
| `/home/new-bill/split` | Tipo de división | `SignedIn` |
| `/home/new-bill/split/total` | Total y "Mesa o referencia" | `SignedIn` |
| `/home/new-bill/split/total/shares` | Reparto personalizado | `SignedIn` |
| `/home/bills` | Cobros pendientes | `SignedIn` |
| `/home/bills/:billId` | Detalle; según el estado, pagada o cerrada | `SignedIn` |
| `/home/bills/:billId/charge/:participantId` | QR de una persona | `SignedIn` |
| `/home/alerts` | Pagos por revisar | `SignedIn` |
| `/home/settings`, `/home/settings/name`, `/home/settings/email` | Configuración | `SignedIn` |

- La ayuda (`4.1`–`4.5`) es una hoja sobre la pantalla actual, y las confirmaciones (`1.9`, `5.6`, `6.5`, `6.8`, `8.7`)
  son diálogos. No tienen ruta.
- Las rutas están anidadas para que "Atrás" de Android regrese a la pantalla correcta.
- Los `id` viajan en la ruta interna, pero nunca se muestran. La app no registra enlaces externos (*deep links*).

### 7.3 Reglas

| Regla | Detalle |
|---|---|
| Un solo `redirect` | Compara el estado de la sesión con la columna "Sesión" y manda a la ruta de ese estado si no coincide |
| `GoRouter` se crea **una vez** | Se actualiza con `refreshListenable`, un puente desde el provider de sesión. Recrearlo perdería la pila de pantallas |
| Después de "Generar cobro" | Ir con `go` a `/home/bills/:billId/charge/:participantId` de la primera persona. El formulario sale de la pila: "Atrás" lleva al detalle y nunca a crear el mismo cobro otra vez |
| Atrás en `/register` | Regresa un paso; en el primero, y con la "×", muestra `1.9` |
| Atrás en `/terms` | No sale de la pantalla: solo "Aceptar" o "Cerrar sesión" |
| `state` no navega | Cambia su estado; la pantalla lo escucha y navega |

---

## 8. Estado con Riverpod

Riverpod 3, sin generador. Solo `Provider`, `NotifierProvider` y `AsyncNotifierProvider`; `StateProvider` y
`ChangeNotifierProvider` quedaron como heredados.

| Provider | Vive | Contiene |
|---|---|---|
| `appConfigProvider`, `httpClientProvider`, `secureStoreProvider`, `serverClockProvider`, `apiClientProvider`, `tokenRefresherProvider` | Toda la app | Piezas de `core` |
| `sessionProvider` | Toda la app | El estado de 7.1 y el `Profile` |
| `loginProvider` | La pantalla | Envío, error y hora en que termina la pausa |
| `registerDraftProvider` | La pantalla | Los 4 pasos. La contraseña solo vive aquí, en memoria |
| `newBillDraftProvider` | El flujo de creación | Personas, método, total, referencia y partes |
| `openBillsProvider` | El inicio y `6.2` | `GET /api/bills?status=OPEN` |
| `billLiveProvider(billId)` | Mientras el detalle o el QR estén abiertos | La cuenta y el estado de la conexión (9.1) |
| `chargeProvider(billId, participantId)` | La pantalla del QR | Solo lo local: petición en curso, último error, "¿No pasó el pago?" abierto |
| `alertsProvider` | El inicio y `6.11` | Pagos por revisar menos los ya revisados en este teléfono |
| `profileEditProvider` | La pantalla | Edición de nombre o correo |

| Regla | Detalle |
|---|---|
| Datos por usuario | Todo provider con datos del usuario observa el `id` de la sesión, así se vacía al cambiar o terminar (AF14) |
| Vida corta | Los de pantalla y flujo son `autoDispose`. `newBillDraftProvider` sobrevive entre pasos porque la pantalla anterior sigue montada |
| Después de un `await` | Comprobar `ref.mounted` antes de cambiar el estado: Riverpod 3 lanza un error si el provider ya se cerró |
| Recursos | Todo temporizador, conexión o escucha se cierra en `ref.onDispose` |
| Pausas | Riverpod 3 pausa los providers de pantallas que no se ven. Por eso la conexión en vivo no es un `StreamProvider`: la maneja un `Notifier` con su propia suscripción |
| Reintentos | Apagados en `ProviderScope` (AF12) |

Cuándo se piden las listas del inicio: al mostrarlo, al volver de segundo plano y al regresar de un cobro. Los pagos por
revisar, además, al recibir `PAYMENT_FLAGGED`. Nunca cada pocos segundos.

---

## 9. Cobro en vivo

### 9.1 Una conexión por cuenta

`billLiveProvider(billId)` pide la cuenta con `GET /api/bills/{billId}`, abre el flujo y publica dos cosas: la última
`Bill` completa y el estado de la conexión (`connecting`, `live`, `polling`, `finished`). Cada aviso `bill`
**reemplaza** la cuenta; `PING` solo reinicia el contador de silencio.

Para leer el flujo: decodificar UTF-8 como *stream* (una letra con acento puede llegar partida en dos), separar por
líneas, juntar `event:` y `data:` hasta la línea vacía e ignorar los nombres de evento desconocidos.

### 9.2 Reconexión

| Situación | Qué hace `billLiveProvider` |
|---|---|
| Aviso `BILL_SETTLED`, `BILL_CLOSED` o `BILL_CANCELLED`, o un `SNAPSHOT` con un estado distinto de `OPEN` | `finished`. No reconecta |
| El flujo terminó sin aviso final y duró más de 1 minuto (Railway corta a los 15) | Reconecta de inmediato |
| Cualquier otro corte o error de red | Espera 1, 2, 5, 10 y 30 s. Vuelve a 1 s cuando llega un `SNAPSHOT` |
| 45 s sin recibir nada | Cierra y reconecta de inmediato |
| `401` | Renueva con `TokenRefresher` y reconecta |
| `404` | "Este cobro ya no está disponible" y regresa a la lista |
| 3 intentos fallidos seguidos | `polling`: pide la cuenta cada 4 s y prueba el flujo cada 30 s |
| La app pasa a segundo plano (`paused`) | Cierra la conexión y los temporizadores |
| La app vuelve (`resumed`) | Pide la cuenta y reconecta |
| Nadie escucha el provider | `ref.onDispose` cierra todo |

No cierren la conexión en `inactive`: ocurre al bajar la cortina de notificaciones.

### 9.3 Qué muestra la pantalla del QR

La pantalla calcula su vista con la cuenta, la hora del servidor y el estado local. Gana **la primera** fila que se
cumpla:

| # | Condición | Pantalla |
|---|---|---|
| 1 | La cuenta está `SETTLED` | `2.9` |
| 2 | La cuenta está `CLOSED` o `CANCELLED` | Regresar al detalle (`6.9`) o a la lista |
| 3 | La persona está `PAID` | `2.8` |
| 4 | Hay un pago incompleto de esta persona sin revisar | `6.12` |
| 5 | Se está pidiendo un QR | Esperando el código (sección 16) |
| 6 | Se pidió un código y falta para `nextQrAvailableAt` | `2.12`, con cuenta regresiva; al llegar a cero lo pide |
| 7 | La última petición falló | `2.7` |
| 8 | Se tocó "¿No pasó el pago?" | `2.11` |
| 9 | `activeQr` existe y no ha vencido | `2.6`, `3.6` o `6.4` |
| 10 | Ninguna de las anteriores | `2.10` |

- **Al entrar:** si hay un `activeQr` vigente, se muestra. Si no, se pide uno. Así no se reemplaza un código que quizá
  alguien ya está pagando.
- **`409 PARTICIPANT_ALREADY_PAID`:** recargar la cuenta; la fila 3 hace el resto.
- **`429 QR_REQUESTED_TOO_SOON`:** usar `retryAfter`; lleva a la fila 6.
- **Vencimiento:** el QR se oculta al llegar a cero en el teléfono, sin esperar `QR_EXPIRED`.
- **"Siguiente persona":** la primera `PENDING` por `position`.
- **Pago incompleto (fila 4):** `PAYMENT_FLAGGED` no dice de quién es. Pidan los pagos por revisar y busquen
  `AMOUNT_MISMATCH` con el mismo `billId` y `participantLabel`. Funciona porque la app no manda `label` y el backend
  numera "Persona 1", "Persona 2"… sin repetir.

### 9.4 Dibujar el QR

Con `pretty_qr_code`: `PrettyQrView.data` y el `qrString` sin cambios. Su estilo por defecto es redondeado y sin margen,
así que hay que pedir lo contrario:

| Ajuste | Valor |
|---|---|
| Forma | `PrettyQrSquaresSymbol` (cuadros), con color `MichiColors.tertiary` |
| Margen | `PrettyQrQuietZone.standard` (4 módulos) |
| Fondo | `MichiColors.qrSurfacePureWhite` |
| Imagen al centro | Ninguna |

Antes de entregar, escanéenlo con la app de un banco real: los bancos no leen todos igual.

---

## 10. Dinero, hora y textos

### 10.1 Dinero

`Centavos` es un tipo propio sobre `int` (por ejemplo, un `extension type`), para no confundir pesos con centavos.

| Operación | Regla |
|---|---|
| Leer de JSON | `(valor * 100).round()`. Es exacto en todo el rango que acepta el backend (hasta $999,999,999,999.99) |
| Enviar a JSON | `centavos / 100`, solo al armar la petición |
| Capturar | Texto → entero, sin pasar por `double` |
| Mostrar | `intl`, con `es_MX`: `$1,000.00` |
| Mínimo por persona | 1 → 1 centavo · 2 a 5 → 1,000 · 6 a 20 → 2,000 |
| Vista previa `EQUAL` | División entera; los centavos que sobran, de uno en uno desde la persona 1 |
| Validar `CUSTOM` | La suma debe ser **igual** al total, en centavos |

La vista previa es solo eso: después de crear el cobro se muestran los montos que devolvió el backend.

### 10.2 Hora

`ServerClock` guarda la diferencia entre el encabezado `Date` de las respuestas y la hora del teléfono, y da la hora
corregida. La usan las cuentas regresivas, la vigencia del access token y la búsqueda de 5.5. Cada cuenta regresiva se
recalcula contra la hora final en cada segundo; no resta de uno en uno, porque se atrasaría en segundo plano.

Las fechas se muestran en la hora local del teléfono ("Hoy · 14:28"). `Cobro de las HH:mm` usa la hora local del momento
en que se toca "Generar cobro".

### 10.3 Textos

- `error_texts.dart` convierte un `ApiFailure` en español. Ningún widget compara un `code`.
- `terms_text.dart` tiene el texto de la guía 11, §5.9, **una sola vez**. Lo usan `1.6`, `1.7`, `7.1` y el flujo 08.
- Solo español de México. No hace falta un sistema de traducciones.

---

## 11. Tema: forui con la identidad de MichiPey

`constants/` sigue siendo la única fuente de colores y fuentes. `michi_forui_theme.dart` solo los **traduce** a un
`FThemeData`. Las pantallas usan componentes de `forui`; Material queda para lo que `forui` no tiene.

`MichiApp` usa `MaterialApp.router` con `theme: MichiTheme.lightTheme`, `locale` `es_MX` y los `localizationsDelegates` y
`supportedLocales` de `FLocalizations`. En su `builder` envuelve todo con `FTheme` y `FToaster`. El
`toApproximateMaterialTheme()` de forui no se usa: reemplazaría el tema de MichiPey.

### 11.1 Colores

Cuidado con los nombres: en MichiPey `secondary` es el **fondo** crema y `tertiary` es el **texto**; en forui no.

| `FColors` | `MichiColors` | Hex |
|---|---|---|
| `background` | `secondary` | `#FAF3E8` |
| `foreground` | `tertiary` | `#3B2820` |
| `primary` / `primaryForeground` | `primary` / `secondary` | `#C85A32` / `#FAF3E8` |
| `secondary` / `secondaryForeground` | `surfaceContainer` / `tertiary` | `#F2E7D5` / `#3B2820` |
| `muted` / `mutedForeground` | `surfaceContainer` / `onSurfaceMuted` | `#F2E7D5` / `#6E584D` |
| `destructive` / `destructiveForeground` | `error` / `secondary` | `#A63A2B` / `#FAF3E8` |
| `error` / `errorForeground` | `error` / `secondary` | `#A63A2B` / `#FAF3E8` |
| `card` | `surfaceContainerLow` | `#FFFBF5` |
| `border` | `outline` | `#D6C4B0` |
| `barrier` | `tertiary` con transparencia | — |

Pendiente y pagado no existen en `FColors`: se toman de `MichiStatusColors`. `brightness` es claro; no hay modo oscuro.

### 11.2 Fuentes

| Parte de forui | Estilo |
|---|---|
| `FTypography.display` | Fredoka, desde `MichiFonts` |
| `FTypography.body` | Nunito, desde `MichiFonts` |
| Botones y etiquetas | Plus Jakarta Sans, en el estilo de cada componente |
| Montos y tiempo | `MichiFonts.amount()` y `MichiFonts.timer()`, directo en el widget |

`google_fonts` registra **cada peso como una familia distinta**. Para cambiar el grosor, pidan otro estilo a
`MichiFonts`; un `copyWith(fontWeight: ...)` engrosa el peso ya cargado y se ve mal.

### 11.3 Componentes

| Uso | Componente |
|---|---|
| Estructura y encabezado | `FScaffold` y `FHeader` |
| Botones | `FButton`: `primary`, `outline` y `destructive`, con área táctil de 48 dp o más |
| Campos | `FTextField` |
| Avisos | `FAlert` |
| Listas de datos | `FTileGroup` |
| Confirmaciones | `FDialog` |
| Ayuda (`4.1`–`4.5`) | Hoja modal de `forui` |
| Íconos | `FLucideIcons`; el logo, con `flutter_svg` y `MichiIcons` |
| Pastel (`3.3`–`3.5`) | `PieChart` de `fl_chart` |

Si un ajuste visual se repite en dos pantallas, va en el tema o en `core/widgets/`, no en cada pantalla.

---

## 12. Almacenamiento y seguridad en Android

Solo `SecureStore` usa `flutter_secure_storage`. Claves:

| Clave | Contenido | Se borra al cerrar sesión |
|---|---|---|
| `session` | Los dos tokens y sus vencimientos, en **un solo** valor | Sí |
| `refresh_in_flight` | Marca de renovación en curso (5.4) | Sí |
| `device_id` | UUID de instalación (documento 01, DF13) | **No** |
| `reviewed_alerts` | `id` de avisos ya revisados, por usuario, con su fecha | No; se eliminan los de más de 8 días |

Los tokens van juntos en un valor para que nunca queden uno nuevo y uno viejo. Si leer el almacenamiento falla (por
ejemplo, por una llave dañada), se trata como "sin sesión": se borra y se va a login.

| Tema | Configuración |
|---|---|
| Internet | Permiso `INTERNET` en el manifiesto principal |
| HTTP sin cifrar | `network_security_config.xml` solo en `android/app/src/debug/` y solo para `10.0.2.2` |
| Copias de seguridad | `android:allowBackup="false"` y reglas `dataExtractionRules` que excluyan todo, también el paso de un teléfono a otro. Un token restaurado en otro teléfono no se puede descifrar |
| Registros | Solo método, ruta **sin `id`**, `status`, `code`, `traceId` y duración, y solo en *debug* |
| Nunca se registra | Tokens, correos, contraseñas, `qrString`, cuerpos ni encabezados |
| Contraseñas | Solo en memoria. Se descartan al enviar o al salir. Campos sin sugerencias del teclado |
| Dependencias | `pubspec.lock` en el repositorio; `forui` se sube a propósito y con pruebas |

---

## 13. Mapa de pantallas

| Pantallas | Ruta o pieza | Provider | Llamadas |
|---|---|---|---|
| 1.1, 1.2, 1.10, 7.9, 7.10, 7.11, 7.12, 8.1 | `/login` | `loginProvider` | `POST /api/auth/login`, `GET /api/auth/me` |
| 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 1.9, 7.1, 7.2, 7.3, 7.4 | `/register` | `registerDraftProvider` | `POST /api/auth/register` |
| 8.2, 8.3, 8.4, 8.5, 8.6, 8.7, 8.8 | `/terms` | `sessionProvider` | `POST /api/auth/me/terms`, `POST /api/auth/logout` |
| 2.1, 5.1, 6.1, 6.10 | `/home` | `openBillsProvider`, `alertsProvider` | `GET /api/bills?status=OPEN`, `GET /api/payments/alerts` |
| 2.2, 2.13, 2.14, 2.15 | `/home/new-bill` | `newBillDraftProvider` | — |
| 2.3, 3.1 | `.../split` | `newBillDraftProvider` | — |
| 2.4, 2.5, 2.16, 2.17, 2.18, 3.2, 6.7 | `.../split/total` | `newBillDraftProvider` | `POST /api/bills` (`EQUAL`) |
| 3.3, 3.4, 3.5 | `.../total/shares` | `newBillDraftProvider` | `POST /api/bills` (`CUSTOM`) |
| 6.2, 6.6 | `/home/bills` | `openBillsProvider` | `GET /api/bills?status=OPEN` |
| 6.3, 6.5, 6.8, 6.9 | `/home/bills/:billId` | `billLiveProvider` | `GET /api/bills/{billId}`, `GET .../events`, `POST .../cancel`, `POST .../close` |
| 2.6, 2.7, 2.8, 2.9, 2.10, 2.11, 2.12, 3.6, 6.4, 6.12 | `.../charge/:participantId` | `billLiveProvider`, `chargeProvider`, `alertsProvider` | `POST .../participants/{participantId}/qr` |
| 6.11 | `/home/alerts` | `alertsProvider` | `GET /api/payments/alerts` |
| 5.2, 5.5, 5.6 | `/home/settings` | `sessionProvider` | `GET /api/auth/me`, `POST /api/auth/logout` |
| 5.3 | `/home/settings/name` | `profileEditProvider` | `PATCH /api/auth/me` |
| 5.4, 7.5, 7.6, 7.7, 7.8 | `/home/settings/email` | `profileEditProvider` | `PATCH /api/auth/me` |
| 4.1, 4.2, 4.3, 4.4, 4.5 | Hoja de ayuda | — | — |

`POST /api/auth/refresh` no tiene pantalla: lo usa `TokenRefresher`. `GET /health/ready` y `GET /api/bank-accounts`
existen, pero la app no los necesita.

---

## 14. Pruebas

Solo con `flutter_test`, `MockClient` (incluido en `package:http`) y `ProviderContainer.test`. Los JSON de prueba son los
ejemplos de la guía 11.

| Qué | Casos que no pueden faltar |
|---|---|
| `Centavos` | Ida y vuelta de `0.01`, `333.34` y el máximo; 1000 entre 3; mínimos con 1, 2, 5, 6 y 20 personas |
| `TokenRefresher` | 5 peticiones con `401` a la vez → **un** refresh; un `401` tardío no renueva otra vez; `429` conserva tokens; respuesta perdida → el token **no** se reenvía; arrancar con `refresh_in_flight` |
| `ApiClient` | Error sin `code`; cuerpo que no es JSON; `403` de términos desde cualquier llamada |
| `sse_parser` | Aviso partido en varios trozos; acento partido a la mitad; `PING`; evento desconocido |
| `billLiveProvider` | Cada fila de 9.2, con tiempo simulado |
| Vista del QR | Cada fila de 9.3 y su prioridad |
| `POST /api/bills` sin respuesta | Encuentra la cuenta creada y no la duplica |
| `redirect` | Cada estado de sesión contra cada grupo de rutas |
| Cambio de usuario | Salir y entrar con otro: no aparece nada del anterior |
| Modelos | Las peticiones no llevan campos de más ni nulos; un valor desconocido no rompe |

Después, la lista de comprobación de la guía 11, §9, y la del [documento 03](03-diferencias-contrato-front-back.md),
sección 7, en un teléfono real.

---

## 15. Orden de construcción

| # | Etapa | Terminada cuando |
|---|---|---|
| 1 | Proyecto, `constants/`, tema, fuentes y `app_config` | Una pantalla de muestra se ve como los wireframes, en modo avión |
| 2 | `core`: dinero, hora, almacenamiento, red y renovación | Pasan sus pruebas de la sección 14 |
| 3 | Sesión: `/splash`, `/login`, `/terms`, `/home` vacío y logout | Entra contra el backend local y sigue dentro después de 16 minutos |
| 4 | Crear un cobro, partes iguales | El cobro aparece en `GET /api/bills?status=OPEN` |
| 5 | Detalle, conexión en vivo y QR | La pantalla cambia sola al confirmarse un pago |
| 6 | Retomar, cancelar y cerrar | Se cierra la app a la fuerza y el cobro se recupera |
| 7 | Reparto personalizado | `3.3`–`3.5` completos |
| 8 | Registro, configuración, pagos por revisar y ayuda | Todas las pantallas de la sección 13 existen |
| 9 | APK *release* contra Railway | Listas de comprobación completas, con un pago real de $0.01 |

Si el tiempo no alcanza, las etapas 1 a 6 ya permiten un cobro completo de principio a fin.

---

## 16. Puntos por decidir

Ninguno impide empezar. Mientras se deciden, usen la columna "Por ahora". El punto 1 ya está decidido.

| # | Punto | Por ahora |
|---|---|---|
| 1 | **Renovación con respuesta perdida. Decidido** (12 de diciembre de 2026): el backend se queda como está y no acepta un token ya renovado | Regla estricta de 5.4, definitiva |
| 2 | **Crear un cobro sin riesgo de duplicarlo (backend).** Se podría aceptar una clave única por intento | Búsqueda de 5.5 |
| 3 | **QR vigente al retomar.** La hoja del flujo 06 (punto 4) describe pedir uno nuevo. Aquí se muestra el que sigue vigente | Como dice 9.3 |
| 4 | **Pantallas sin wireframe:** sin conexión al abrir, "Creando el código…", aviso de conexión inestable y cobro cancelado desde otro teléfono | Mismo estilo de `2.7` y `2.12`, con textos cortos |
| 5 | **Nombres de personas.** `6.3` y `6.11` muestran "Ana", pero ninguna pantalla permite escribir un nombre | Siempre "Persona N" |
| 6 | **Contraste.** El texto crema sobre terracota tiene 3.84:1; se recomienda 4.5:1 para texto normal y 3:1 para texto grande | Botones principales en negrita de 19 px o más |
| 7 | **La pantalla se apaga mostrando el QR.** Evitarlo requiere otra librería o código nativo de Android | Se deja apagar; al volver se reconecta sola |
| 8 | **Ayuda de contraseña en el login** (guía 11, §5.10). `1.1` no muestra el texto | Agregarlo debajo de "Iniciar sesión" |
