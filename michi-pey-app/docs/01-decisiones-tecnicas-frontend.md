# Decisiones técnicas y selección de librerías del frontend (DF1–DF13)

> **Propósito de este documento:** Reunir el análisis de dependencias y las decisiones técnicas que debemos cerrar **antes** de definir la arquitectura de carpetas y escribir código Flutter en `michi-pey-app`. Sigue el mismo enfoque de trazabilidad y sencillez que la documentación del backend (`michi-pey-backend/docs`).

**Fecha:** 8 de diciembre de 2026 (actualizado el 12 de diciembre de 2026 con D19–D25 del documento 03; homologado con los documentos 02, 03 y 04 el 10 de diciembre de 2026; DF13 y tabla de alineación agregadas el mismo día, documento 03, D11–D18)  
**Estado general:** Cerrado. El 12 de diciembre de 2026 el equipo confirmó todas las librerías recomendadas (DF5–DF12). La arquitectura está en [`05-arquitectura-frontend.md`](05-arquitectura-frontend.md)  
**Referencias base:**
- Contrato de la API y flujos reales: `michi-pey-backend/docs/11-consumo-api-frontend.md`
- Diseño y decisiones del backend (D1–D32): `michi-pey-backend/docs/diseno-backend-2026-11-28.pdf` y `08-entorno-local-y-webhooks.md`
- Sistema de diseño visual: `michi-pey-app/docs/michi-pey-design.md`
- Diferencias entre lo pedido y lo implementado en el backend: `michi-pey-app/docs/03-diferencias-contrato-front-back.md`
- Wireframes de alta fidelidad: `michi-pey-app/docs/high-fidelity-wireframes/`

---

## Contenido

1. [Alcance real del frontend y alineación con el backend](#1-alcance-real-del-frontend-y-alineación-con-el-backend)
2. [Resumen de decisiones (DF1–DF13)](#2-resumen-de-decisiones-df1df13)
3. [Dependencias base ("sí o sí")](#3-dependencias-base-sí-o-sí)
4. [Decisiones técnicas elegidas](#4-decisiones-técnicas-elegidas)
5. [Qué NO necesitamos instalar](#5-qué-no-necesitamos-instalar)
6. [Seguridad y salud de dependencias (cadena de suministro)](#6-seguridad-y-salud-de-dependencias-cadena-de-suministro)
7. [Decisiones confirmadas](#7-decisiones-confirmadas)

---

## 1. Alcance real del frontend y alineación con el backend

La app de **MichiPey** (Flutter, **Android primero**) es una herramienta interna para el personal de un negocio local (un negocio por instalación, según D10). El registro es abierto y **cada usuario solo ve y opera las cuentas que él creó** (decisiones del 10 de diciembre de 2026). Su alcance real es acotado y directo:

1. **Sesión con el backend propio:** registro (`POST /api/auth/register`), login con correo/contraseña (`POST /api/auth/login`), validación al arrancar (`GET /api/auth/me`), renovación automática de JWT cada 15 min con *refresh token* rotativo de un solo uso (`POST /api/auth/refresh`) y cierre de sesión (`POST /api/auth/logout`).
2. **Creación y división de cuentas:** de 1 a 20 personas, reparto `EQUAL` (con aviso de centavos sobrantes) o `CUSTOM` (con gráfico de pastel proporcional y validaciones de mínimos por tamaño de grupo).
3. **Cobro en vivo con QR CoDi:** solicitar el texto del QR al backend (`POST .../qr`), dibujarlo tal cual sobre fondo blanco puro (`#FFFFFF`), mostrar cuenta regresiva de 20 minutos, respetar la pausa de 15 segundos entre QRs de la misma persona (`nextQrAvailableAt` / `429`) y actualizar la pantalla automáticamente mediante **SSE** (`GET /api/bills/{billId}/events`) hasta liquidar, cerrar o cancelar la cuenta. Si el pago no pasó, reintentar con la misma persona (documento 03, D21).
4. **Retomar cobros:** al arrancar, listar las cuentas abiertas del usuario (`GET /api/bills?status=OPEN`) para retomar un cobro si la app se cerró, cerrar uno con pendientes (`POST .../close`) y mostrar los pagos por revisar (`GET /api/payments/alerts`).
5. **Ayuda contextual (`?`) y Configuración básica:** pantallas informativas de reglas de cobro y perfil sencillo: ver y editar nombre y correo (`GET` y `PATCH /api/auth/me`) y cierre de sesión.

### Notas importantes de alineación con el backend actual

Al cruzar los wireframes con la documentación vigente del backend (`11-consumo-api-frontend.md` y D1–D32), conviene tener presentes estos puntos:

| Punto | Qué tiene hoy el backend | Qué implica para el frontend |
|---|---|---|
| **Canal de cobro CoDi** | Solo **QR CoDi** (D15, D21). Las notificaciones *push* de CoDi quedaron fuera de esta versión. | No necesitamos integrar Firebase Cloud Messaging ni SDKs de notificaciones *push*. |
| **Registro y edición de perfil** | Existen `POST /api/auth/register`, `GET /api/auth/me` (devuelve `id`, `displayName` y `email`) y `PATCH /api/auth/me` (cambiar el correo pide `currentPassword`). | Las pantallas de los wireframes 01 y 05 se conectan directo. Detalles y diferencias con lo que se pidió: documento 03 (D1–D5, D8–D10). |
| **Cuentas por usuario** | Cada usuario solo ve sus cuentas; las de otro responden `404`. Existe `GET /api/bills?status=OPEN` para retomar cobros. | Retomar un cobro desde otro teléfono requiere el mismo usuario (documento 03, D6 y D7). |
| **Sesión por teléfono y términos** | El login lee `X-Device-Id` y `X-Device-Name`; 5 contraseñas incorrectas pausan 5 minutos solo ese teléfono (`429 LOGIN_TEMPORARILY_LOCKED`). `GET /api/auth/me` trae `termsAccepted`; sin aceptar, todo responde `403 TERMS_ACCEPTANCE_REQUIRED`. | DF13 para el identificador y el modelo del teléfono; flujos 07 y 08; documento 03, D11–D17. |
| **Cuentas receptoras y cancelación** | Existen `GET /api/bank-accounts` (opcional, usa `isDefault: true` por defecto) y `POST /api/bills/{id}/cancel` (solo si nadie ha pagado). | No se requieren librerías extra; solo incluir ambos casos en los modelos JSON y en la pantalla de cuenta abierta. |
| **Cierre y pagos por revisar** | `POST /api/bills/{id}/close` (solo si ya pagó alguien; estado `CLOSED` y `closedAt`) y `GET /api/payments/alerts`. | Sin librerías extra. Los `id` de avisos ya revisados se guardan en el teléfono (no son secretos; documento 03, D19 y D20). |

---

## 2. Resumen de decisiones (DF1–DF13)

Criterios de selección acordados: **sencillez**, **buena documentación**, **mantenimiento activo** y **sin vulnerabilidades conocidas ni dependencias infladas**.

| # | Área | Estado | Elegida | Alternativas descartadas |
|---|---|---|---|---|
| **DF1** | Almacenamiento seguro de tokens | **Base (sí o sí)** | `flutter_secure_storage` (`^11.x`) | Ninguna en texto plano (prohibido `shared_preferences` por contrato §5.1) |
| **DF2** | Tipografías oficiales | **Base (sí o sí)** | `google_fonts` (`^9.x`) *(o fuentes locales en `assets/fonts/`)* | Fuentes locales empaquetadas (sin red) |
| **DF3** | Íconos y logo SVG | **Base (sí o sí)** | `flutter_svg` (`^2.6.x`) | — |
| **DF4** | Formateo de MXN y fechas | **Base (sí o sí)** | `intl` (`^0.20.x`, oficial Dart) | — |
| **DF5** | Sistema de diseño UI | **Confirmada** (12-dic-2026) | `forui` | `shadcn_ui` / `shadcn_flutter`, `moon_design` |
| **DF6** | Cliente HTTP y avisos SSE | **Confirmada** (12-dic-2026) | `http` (`^1.7.x`, oficial Dart) | `dio` (`^5.11.x`) |
| **DF7** | Serialización JSON y modelos | **Confirmada** (12-dic-2026) | `json_serializable` + `json_annotation` | Serialización manual (`dart:convert`), `freezed` |
| **DF8** | Routing y guardia de sesión | **Confirmada** (12-dic-2026) | `go_router` (`^18.x`, oficial Flutter) | `Navigator` nativo, `auto_route` |
| **DF9** | Manejo de estado | **Confirmada** (12-dic-2026) | `flutter_riverpod` (`^3.x`, sin codegen) | `provider` (`^6.x`), `flutter_bloc` (`^9.x`) |
| **DF10** | Renderizado de QR CoDi | **Confirmada** (12-dic-2026) | `pretty_qr_code` | `qr_flutter` / `qr_flutter_plus` |
| **DF11** | Gráfico de pastel e íconos | **Confirmada** (12-dic-2026) | `fl_chart` (`^1.3.x`); íconos Lucide incluidos en `forui` | `CustomPainter` nativo; `lucide_icons_flutter` (repetido con `forui`) |
| **DF12** | Precisión monetaria en formularios | **Confirmada** (12-dic-2026) | Enteros en centavos (`int`) nativos | Paquete `decimal` |
| **DF13** | Identificador de instalación y modelo del teléfono | **Base (sí o sí)** | UUID v4 con `Random.secure()` en `flutter_secure_storage` + `device_info_plus` | MAC, IMEI o Android ID (descartados) |

---

## 3. Dependencias base ("sí o sí")

Estas cuatro librerías están prácticamente fijadas por el contrato del backend (`11-consumo-api-frontend.md`) y por la guía visual (`michi-pey-design.md`).

### DF1 · Almacenamiento seguro de credenciales (`flutter_secure_storage`)
- **Por qué es obligatoria:** La guía del backend (§5.1) exige guardar `accessToken` (15 min) y `refreshToken` (7 días) en el almacenamiento cifrado del sistema operativo (**Android Keystore** / Keychain en iOS), **nunca** en `SharedPreferences` en texto plano ni en logs, y **nunca** guardar la contraseña.
- **Versión y nota de seguridad crítica (`^11.2.0`):** Google depreció `androidx.security:security-crypto` (`EncryptedSharedPreferences`) por problemas de corrupción de llaves y bloqueos en el hilo principal. A partir de la v10/v11, `flutter_secure_storage` eliminó la opción obsoleta `encryptedSharedPreferences: true` y utiliza cifrado nativo (**RSA-OAEP + AES-GCM** respaldado por Android Keystore). Arrancar directo en `^11.x` evita deuda técnica y riesgos de librerías deprecadas.

### DF2 · Tipografías (`google_fonts`)
- **Por qué es obligatoria:** `michi-pey-design.md` define 4 familias oficiales (`Fredoka`, `Plus Jakarta Sans`, `Nunito` y `JetBrains Mono` con `tabularFigures()`).
- **Mantenimiento:** Paquete publicado oficialmente por el equipo de Material/Flutter (`material.io` en pub.dev).
- **Nota práctica para comercios:** Si un teléfono abre la app por primera vez sin buena conexión, `google_fonts` puede descargarlas o cargarlas directo desde `assets/fonts/` (descargando los `.ttf` una vez en el repo). Esta segunda modalidad híbrida (mismo paquete `google_fonts` con archivos locales en `assets/`) garantiza carga instantánea y 100% offline.

### DF3 · Recursos SVG (`flutter_svg`)
- **Por qué es obligatoria:** `michi-pey-design.md` (§7) establece que el logo (`michipey_logo.svg`) y los gráficos vectoriales viven en `assets/svg/` y se renderizan con `flutter_svg`.
- **Mantenimiento:** Paquete oficial mantenido por la comunidad principal de Flutter (`flutter.dev` / `dnfield`), estable en v2.3+.

### DF4 · Formateo de montos MXN y fechas locales (`intl`)
- **Por qué es obligatoria:** El backend entrega montos numéricos (`1000.00`, `0`) que deben mostrarse siempre con 2 decimales y separador de miles (`$1,000.00 MXN`), además de fechas en UTC ISO 8601 que deben convertirse a hora local únicamente al mostrarlas (§3).
- **Mantenimiento:** Paquete oficial del equipo de Dart (`dart.dev`), sin dependencias riesgosas.

### DF13 · Identificador de instalación y modelo del teléfono (`device_info_plus`)
- **Por qué es obligatoria:** desde el 10 de diciembre de 2026 el login manda `X-Device-Id` y `X-Device-Name` (guía 11, §5.8; documento 03, D11). Con eso el backend pausa solo el teléfono que se equivoca de contraseña y mantiene una sesión por teléfono.
- **Identificador (`X-Device-Id`):** un UUID v4 creado **una sola vez** al primer arranque con `Random.secure()` (16 bytes aleatorios con los bits de versión y variante) y guardado en `flutter_secure_storage` (DF1). Se envía igual en cada login. Al desinstalar se pierde y se crea otro: es lo esperado.
- **Modelo (`X-Device-Name`):** `device_info_plus` (familia `plus_plugins` de Flutter Community) da marca, modelo y versión de Android, por ejemplo `Samsung SM-A546E - Android 14`. Antes de enviarlo, quitar acentos y cualquier carácter fuera de ASCII imprimible y cortar a 100 caracteres: un encabezado con `ñ`, `·` o emojis hace que el servidor responda `400`.
- **Descartados:** la **MAC** no sirve (Android 6+ devuelve `02:00:00:00:00:00` a las apps y Android 10+ usa una MAC aleatoria por red); el **IMEI** y el **Android ID** son identificadores persistentes del teléfono que Google Play restringe y que exigirían declararlos como datos sensibles. El identificador de instalación es menos invasivo y suficiente.
- **Privacidad:** el backend guarda el modelo y solo un HMAC del identificador. El aviso de privacidad debe mencionarlo (documento 04, 2.10).

---

## 4. Decisiones técnicas elegidas

> El 12 de diciembre de 2026 el equipo confirmó la opción recomendada en cada punto. El análisis se conserva para saber
> por qué se eligió cada una; las alternativas quedan descartadas.

### DF5 · Sistema de diseño UI

**El problema:** Evitar la estética genérica de Material Design 3 y el "AI slop", pero sin construir cada botón, input, diálogo y hoja modal desde cero.

| Opción | Dependencia de Material | Enfoque móvil táctil | Curva y documentación | Comentario para MichiPey |
|---|---|---|---|---|
| **`forui`** *(Base de los wireframes)* | Cero (construido sobre `widgets.dart`) | Excelente (variante `touch` nativa) | Muy clara y concisa | Encaja exacto con nuestra estética artesanal: bordes finos `1px`, cero sombras artificiales, `FHeader`, `FTileGroup`, `FDialog`, `FAlert`. |
| **`shadcn_ui` / `shadcn_flutter`** | Cero | Buena (orientado también a web/desktop) | Muy completa | Catálogo muy grande; ligeramente más orientado a dashboards/escritorio que a flujos móviles rápidos. |
| **`moon_design`** | Usa `ThemeExtension` | Muy buena (apps de consumo) | Buena, más extensa | Muy estructurado por tokens, pero con más capas de configuración inicial para una app pequeña. |

> **Elegida:** `forui`, la misma de los wireframes. Pide **Flutter 3.50 o superior** y Dart 3.14 o superior. Todavía es
> `0.x`: una versión menor (de `0.28` a `0.29`) puede traer cambios que rompan código, así que se sube a propósito y con
> pruebas, nunca por accidente.

---

### DF6 · Cliente HTTP y avisos en vivo (SSE)

**El problema:** La app necesita hablar con dos tipos de endpoints del backend:
1. **REST JSON** (`register`, `login`, `refresh`, `logout`, `me` (lectura y edición), `bank-accounts`, `bills` (crear, consultar y listar abiertas), `qr`, `cancel`, `close`) y `payments/alerts`, donde cualquier `401` sin `code` debe renovar la sesión **una sola vez en paralelo** (*single-flight lock*, porque usar dos veces el mismo `refreshToken` provoca que el backend revoque toda la sesión por sospecha de robo, §5.3).
2. **Server-Sent Events (`GET /api/bills/{billId}/events`)**, una conexión HTTP abierta que envía texto `event:` / `data:` línea por línea con encabezado `Authorization: Bearer <token>` (§7.1).

| Opción | Oficial / Mantenimiento | Manejo de SSE en Android | Manejo del refresh `401` (single-flight) | Simplicidad |
|---|---|---|---|---|
| **`http` (`^1.6.x`)** | **Oficial (`dart.dev`)**, ligero y cero sorpresas | Excelente y directo con `client.send()` → `StreamedResponse` *(recomendado explícitamente en §7.1 del backend)* | Requiere escribir una clase pequeña (~40 líneas) que extienda `BaseClient` con un `Completer` para encolar peticiones durante el refresh | **Muy simple** y transparente |
| **`dio` (`^5.11.x`)** | Muy maduro (`flutterchina` / comunidad activa) | Soportado con `ResponseType.stream` | Muy cómodo gracias a `QueuedInterceptor`, que serializa automáticamente los `401` concurrentes | Más pesado y con más abstracciones de las que necesitamos |

**Recomendación:** **`http` (`^1.6.x`)**.
- **Por qué:** Es oficial del equipo Dart, ya lo tienes en mente como dependencia base, es el cliente recomendado explícitamente en la guía del backend para leer SSE con `StreamedResponse`, y nuestra API tiene solo 17 endpoints (guía 11 del backend, §6). Un `AuthHttpClient` de ~40 líneas sobre `http.BaseClient` resuelve el *single-flight refresh* de forma 100% visible, fácil de probar y sin magia oculta.
- **Cuándo se habría elegido `dio`:** Solo para usar `QueuedInterceptor` ya hecho en lugar de escribir ese pequeño candado de refresh, o si planeas agregar interceptores de caché/cancelación avanzada más adelante.

---

### DF7 · Serialización JSON y modelos de datos

**El problema:** Convertir de ida y vuelta los objetos JSON de la API (`AuthTokens`, `Profile`, `Bill`, `BillSummary`, `Participant`, `ActiveQr`, `BillEvent`, `BankAccount`, `ApiProblemError`, más los cuerpos de registro y edición de perfil) respetando dos reglas estrictas del backend (§3 y §4):
- Nombres en `camelCase`.
- **Campos desconocidos se rechazan con `400`** (no podemos mandar propiedades sobrantes en el cuerpo).

| Opción | ¿Usa generación de código (`build_runner`)? | Riesgo de errores de tipeo en JSON | Simplicidad | Documentación y soporte |
|---|---|---|---|---|
| **`json_serializable` + `json_annotation`** | Sí (`dart run build_runner build`) | Muy bajo (genera `fromJson`/`toJson` tipados) | Alta (solo anotar `@JsonSerializable()`) | **Oficial (`dart.dev`)**, estándar de la industria |
| **Manual con `dart:convert`** | **No** (cero `build_runner`, compilación instantánea) | Bajo-medio (se cubre fácil con pruebas unitarias de los ~11 DTOs) | **Máxima** (cero dependencias externas) | Nativo de Dart |
| **`freezed` + `json_serializable`** | Sí (más pesado en `build_runner`) | Muy bajo + agrega `copyWith`, igualdad y *unions* | Media (más sintaxis y fricción en actualizaciones mayores de Dart) | Muy buena (`rrousselGit`) |

**Recomendación:** **`json_serializable` (`^6.15.x`) + `json_annotation` (`^4.12.x`)** (con `build_runner` solo en `dev_dependencies`).
- **Por qué:** Esta es la librería estándar de Dart para construir modelos JSON ("la típica librería para JSON"). Es mantenida por el equipo oficial de Dart (`google.dev` / `dart.dev`), evita errores silenciosos al mapear los campos exactos del contrato y no añade nada innecesario en tiempo de ejecución.
- **Alternativa descartada:** Como en todo el proyecto solo hay **unos 11 modelos JSON pequeños**, si prefieres evitar por completo `build_runner`, escribir `factory ...fromJson` y `toJson()` a mano con `dart:convert` (y validarlos con tests unitarios contra los JSON reales de `11-consumo-api-frontend.md`) es una alternativa perfectamente válida y libre de generadores. Descartaríamos `freezed` de entrada para no añadir complejidad extra innecesaria.

---

### DF8 · Routing y navegación

**El problema:** Controlar pantallas encadenadas (Login → Home → Comensales → Método → Total → División → QR → Cierre, más Registro, Configuración y Retomar cobro) y sobre todo **proteger rutas según la sesión**: si `GET /api/auth/me` falla al abrir la app, si el refresh token es revocado (`401 INVALID_REFRESH_TOKEN`) o si el usuario cierra sesión, la app debe limpiar la pila y mandar automáticamente a `/login` sin dejar pantallas atrás con el botón "Atrás" de Android.

| Opción | Oficial / Mantenimiento | Guardia de sesión (`redirect`) | Curva de aprendizaje | Generación de código |
|---|---|---|---|---|
| **`go_router` (`^18.x`)** | **Oficial (`flutter.dev`)** | Nativo y reactivo (`redirect` + `refreshListenable`) | Baja; documentación oficial paso a paso | No requiere |
| **`Navigator` nativo (1.0)** | Nativo de Flutter | Manual en cada transición y limpieza de pila | Muy baja para apps sin auth, pero incómoda al expulsar sesión desde cualquier pantalla | No requiere |
| **`auto_route`** | Comunidad activa | Muy completo | Media-alta | Sí (`build_runner`) |

**Recomendación:** **`go_router` (`^18.x`)**.
- **Por qué:** Es mantenido oficialmente por el equipo de Flutter, no necesita generación de código, maneja de forma limpia el botón atrás de Android y su `redirect` centralizado resuelve exactamente el flujo de expiración de sesión y logout del backend en un solo lugar.

---

### DF9 · Manejo de estado (State Management)

**El problema:** Necesitamos coordinar tres tipos de estado:
1. **Sesión global:** usuario actual, tokens y estado autenticado/no autenticado (que además alimenta el `redirect` de `go_router`).
2. **Borrador de nueva cuenta:** número de personas, método (`EQUAL`/`CUSTOM`), total y montos por persona antes de enviar `POST /api/bills`.
3. **Cuenta activa en vivo (SSE):** el backend simplifica muchísimo esto (§7.2): *"cada aviso `bill` trae la cuenta completa y actual: reemplacen todo el estado con ella"*. Lo realmente importante es **abrir/cerrar la conexión SSE limpiamente** al entrar/salir de la pantalla o pasar a segundo plano, y el temporizador de 20 min + cooldown de 15 s.

| Opción | Simplicidad | Manejo de flujos en vivo (SSE / `AsyncValue`) | Pruebas unitarias | Ecosistema y documentación |
|---|---|---|---|---|
| **`flutter_riverpod` (`^3.x`, sin generador)** | Alta (si se usa sin `riverpod_generator`) | **Sobresaliente**: `AsyncValue` (cargando/datos/error) y `.autoDispose` cierran automáticamente el SSE y los timers al salir de pantalla | Excelentes (permite inyectar mocks sin `BuildContext`) | Excelente, muy extendida |
| **`provider` (`^6.x`)** | **Muy alta** (`ChangeNotifier` clásico de Flutter) | Buena, aunque hay que gestionar manualmente `dispose()`, `loading`/`error` y suscripciones de streams | Buenas | Oficialmente recomendada por Flutter para proyectos sencillos |
| **`flutter_bloc` (`^9.x`)** | Media (más archivos: `Event`, `State`, `Bloc` o `Cubit`) | Muy sólida y predecible | Excelentes | Muy buena, ideal para equipos grandes |

**Recomendación:** **`flutter_riverpod` (`^3.x`) en modo clásico (sin `riverpod_generator`)**.
- **Por qué:** Te da el mejor equilibrio entre sencillez y seguridad en tiempo real. Cuando el usuario sale de la pantalla de cobro o se liquida la cuenta, `autoDispose` libera el stream SSE y el temporizador del QR automáticamente sin fugas de memoria; además facilita inyectar el cliente HTTP y el almacenamiento seguro sin depender del árbol de widgets ni de `get_it`.
- **Alternativa descartada:** **`provider` (`^6.x`)** con `ChangeNotifier` (o **`Cubit`** de `flutter_bloc` sin eventos) también alcanza de sobra para el tamaño de MichiPey, con todavía menos conceptos nuevos.

---

### DF10 · Renderizado del código QR CoDi

**El problema:** Dibujar exactamente la cadena `qrString` que entrega `POST .../qr` (puede ser larga, estándar CoDi de Banxico) sobre fondo `#FFFFFF` con margen generoso y excelente contraste para que cualquier app bancaria en Android la escanee al instante (§6.4 y `michi-pey-design.md` §9.2).

| Opción | Mantenimiento actual (2026) | Base de generación | Riesgo de compatibilidad |
|---|---|---|---|
| **`pretty_qr_code`** | **Activo** y actualizado para Dart 3 / Flutter moderno | Paquete oficial `qr` | Muy bajo; soporta modo clásico cuadrado de alto contraste (recomendado para CoDi) y margen configurable |
| **`qr_flutter`** *(mencionado como ejemplo en la guía backend)* | Mantenimiento lento/irregular del autor original | Paquete `qr` | Puede requerir forks comunitarios (`qr_flutter_plus`) en versiones nuevas de Flutter |

**Recomendación:** **`pretty_qr_code`** (configurado en estilo **clásico cuadrado de alto contraste** `#000000` o `#3B2820` sobre `#FFFFFF`, con `errorCorrectLevel` adecuado para cadenas CoDi largas y sin adornos que dificulten el escaneo bancario).

---

### DF11 · Gráfico de pastel (Flujo Personalizado) e Íconos

1. **Gráfico de pastel proporcional (Flujo 03):**
   - **Opción A — `fl_chart` (`^1.3.x`):** La librería de gráficas más consolidada y mantenida de Flutter; ofrece `PieChart` con secciones interactivas al toque y animaciones suaves listas para usar.
   - **Opción B — `CustomPainter` nativo de Flutter:** Como MichiPey solo dibuja **un único gráfico de dona/pastel sencillo** (de 2 a 20 rebanadas), implementarlo con `CustomPainter` en ~60 líneas evita agregar una librería grande y da control total sobre los trazos artesanales.
   - **Elegida:** **`fl_chart`**.

2. **Íconos vectoriales de trazo fino:**
   - **Elegidos:** los íconos Lucide que ya incluye **`forui`** (DF5). No se instala `lucide_icons_flutter`.

---

### DF12 · Precisión monetaria en validaciones locales

**El problema:** El backend calcula y valida todo en `decimal` / `numeric(14,2)` (D4) y la guía indica **no recalcular `paidAmount` ni `pendingAmount`** en la app (§3). Sin embargo, en la pantalla de creación de cuenta el usuario captura montos y la app debe validar *antes de enviar* (§4.2):
- Que cada parte cumpla el mínimo (`$0.01`, `$10.00` o `$20.00`).
- En `CUSTOM`, que la suma de las partes sea **exactamente igual** al `totalAmount`.
- En `EQUAL`, previsualizar el reparto de centavos sobrantes desde la posición 1.

Usar `double` en Dart puede provocar errores clásicos de punto flotante (`0.1 + 0.2 != 0.3`).

| Opción | Dependencias extra | Precisión | Simplicidad |
|---|---|---|---|
| **Enteros en centavos (`int`)** | **Ninguna** | Exacta al centavo (`$100.02` = `10002`) | **Máxima** (aritmética entera estándar) |
| **Paquete `decimal`** | 1 librería externa (`decimal` + `rational`) | Exacta a precisión arbitraria | Alta, pero sobrada si solo operamos en MXN con 2 decimales |

**Recomendación:** **Enteros en centavos (`int`)** en un helper pequeño del dominio frontend (conversión solo al leer/enviar JSON). Cero dependencias externas, cero errores de redondeo.

---

## 5. Qué NO necesitamos instalar

Mantener `pubspec.yaml` pequeño reduce vulnerabilidades (OWASP A03, igual que D27 en el backend) y acelera el desarrollo:

| Paquete que descartamos | Por qué NO hace falta |
|---|---|
| `shared_preferences` | Prohibido para tokens (§5.1). Hoy no guardamos preferencias locales no sensibles: el nombre y correo viven en el backend, y las cuentas abiertas se recuperan con `GET /api/bills?status=OPEN` (no hace falta guardar el último `billId` en el teléfono). |
| `firebase_core` / `firebase_messaging` | El backend actual opera 100% con QR CoDi + SSE, sin notificaciones *push*. |
| SDKs o clientes de Pey | **Prohibido por D21:** la app nunca habla con Pey ni guarda su API key. |
| Paquetes de terceros para SSE (`flutter_client_sse`, etc.) | Muchos están poco mantenidos o no soportan bien encabezados `Authorization` + reconexión personalizada. Leer el flujo de `http.StreamedResponse` línea por línea toma ~35 líneas limpias y totalmente controladas. |
| `get_it` / `injectable` | Innecesario: `flutter_riverpod` ya resuelve la inyección de dependencias para este tamaño de app. |
| `connectivity_plus` *(opcional)* | No es obligatorio de inicio: la estrategia de reconexión SSE con espera creciente (`1s, 2s, 5s, 10s, 30s`) + respaldo de `GET /api/bills/{id}` cada 3–5 s y `WidgetsBindingObserver` (nativo de Flutter para segundo plano) cubren toda la tabla §7.3 del backend. |

---

## 6. Seguridad y salud de dependencias (cadena de suministro)

Siguiendo el mismo estándar de seguridad que el backend (sección 6 de `diseno-backend-2026-11-28.pdf`):

1. **Prioridad a paquetes oficiales (`dart.dev` / `flutter.dev`):** `http`, `go_router`, `intl`, `json_serializable`, `google_fonts` y `flutter_svg` provienen de equipos oficiales o directamente ligados al núcleo de Flutter/Dart.
2. **Sin vulnerabilidades conocidas activas:** Al 8 de diciembre de 2026 ninguno de los paquetes recomendados presenta CVEs activos conocidos en sus versiones estables indicadas. En particular, usar `flutter_secure_storage ^11.x` elimina por completo la dependencia deprecada `androidx.security:security-crypto`.
3. **Versiones bloqueadas en `pubspec.lock`:** Con las dependencias ya decididas, `pubspec.lock` debe versionarse en git para que el proyecto compile exactamente las mismas versiones verificadas.
4. **Cero secretos ni URLs fijas en código:** `API_BASE_URL` entra exclusivamente por `--dart-define` (§1 de la guía backend).
5. **Tráfico HTTP sin cifrar aislado:** Solo permitido hacia `10.0.2.2` y únicamente en compilaciones *debug* mediante `network_security_config.xml` de Android (§2.2). Nunca en *release*.
6. **Cero datos sensibles en logs:** Ni `accessToken`, ni `refreshToken`, ni contraseñas, ni `qrString` deben imprimirse con `debugPrint` en producción.

---

## 7. Decisiones confirmadas

El equipo confirmó **todas** las librerías el 12 de diciembre de 2026. Versiones revisadas ese día en pub.dev:

| # | Para qué | Elegida | Versión |
|---|---|---|---|
| DF1 | Tokens cifrados | `flutter_secure_storage` | `^11.2.0` |
| DF2 | Tipografías | `google_fonts` | `^9.0.0` |
| DF3 | SVG | `flutter_svg` | `^2.6.0` |
| DF4 | Montos y fechas | `intl` | `^0.20.3` |
| DF5 | Diseño UI e íconos | `forui` | `^0.28.1` |
| DF6 | HTTP y avisos en vivo | `http` | `^1.7.0` |
| DF7 | Modelos JSON | `json_annotation`; en desarrollo `json_serializable` y `build_runner` | `^4.12.0`; `^6.15.2` y `^2.17.1` |
| DF8 | Navegación | `go_router` | `^18.2.0` |
| DF9 | Estado | `flutter_riverpod`, sin generador | `^3.5.0` |
| DF10 | QR | `pretty_qr_code`, clásico y sin logotipo | `^3.6.0` |
| DF11 | Gráfico de pastel | `fl_chart` | `^1.3.2` |
| DF12 | Dinero | Enteros en centavos, sin paquete | — |
| DF13 | Modelo del teléfono | `device_info_plus` | `^13.3.0` |

- **Flutter 3.50 o superior** (Dart 3.14 o superior), por `forui`.
- **Comprobado juntas** el 12 de diciembre de 2026 en un proyecto vacío con Flutter 3.50.3: las versiones de la tabla se
  instalan sin conflictos y el análisis de Dart no marca errores. No se compiló un APK.
- **`material_ui` (`^1.13.0`, oficial de Flutter):** desde Flutter 3.47, `package:flutter/material.dart` está obsoleto y
  Material vive en ese paquete. Un proyecto nuevo ya lo trae. Importen `package:material_ui/material_ui.dart`; `forui`
  también lo usa.
- **Íconos:** la clase se llama `FLucideIcons` (por ejemplo, `FLucideIcons.tag`) y viene con `forui`.
- **Avisos de seguridad:** ninguno vigente en pub.dev para estas versiones. El único registrado, de `http`
  (GHSA-4rgh-jx4f-qfcq), afecta a versiones anteriores a la 0.13.3.
- **Registro y perfil:** el backend ya los tiene desde el 10 de diciembre de 2026; las pantallas se conectan directo.

**Lo que sigue:** [`05-arquitectura-frontend.md`](05-arquitectura-frontend.md) define carpetas, capas, red, estado y cómo
convive el tema de `forui` con los colores y fuentes de `michi-pey-design.md`.
