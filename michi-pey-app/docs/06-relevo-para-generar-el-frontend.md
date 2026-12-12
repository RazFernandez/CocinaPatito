# Relevo: generar el frontend de MichiPey

**Fecha:** 12 de diciembre de 2026
**Para:** la sesión de Claude (u otro agente) que va a programar la app Flutter, sin haber visto las conversaciones
anteriores.
**Qué es:** el punto de entrada. Resume el producto, el backend, las reglas y lo ya decidido, y dice qué leer en cada
etapa. No repite los demás documentos: los enlaza.

## Contenido

1. [Cómo empezar](#1-cómo-empezar)
2. [Estado actual](#2-estado-actual)
3. [Reglas que no se negocian](#3-reglas-que-no-se-negocian)
4. [El backend en una página](#4-el-backend-en-una-página)
5. [Decisiones cerradas](#5-decisiones-cerradas)
6. [Qué leer en cada etapa](#6-qué-leer-en-cada-etapa)
7. [Preparar la computadora](#7-preparar-la-computadora)
8. [Probar contra el backend local](#8-probar-contra-el-backend-local)
9. [Pendientes](#9-pendientes)
10. [Bitácora del relevo](#10-bitácora-del-relevo)

---

## 1. Cómo empezar

**Persona:** antes de abrir la otra cuenta, sube los cambios pendientes (sección 2). Luego abre Claude en la carpeta del
repositorio y pega esto:

```text
Vas a generar la app Flutter de MichiPey en michi-pey-app. Tienes mi autorización para escribir código en esa carpeta.
Lee primero michi-pey-app/docs/06-relevo-para-generar-el-frontend.md y sigue sus reglas.
Empieza por la etapa 1 del documento 05, sección 15. Al terminar cada etapa, corre las pruebas, actualiza la bitácora
de la sección 10 y detente para que yo revise.
No hagas commits ni push: git lo manejo yo. No modifiques el backend. Respóndeme en español.
```

**Agente:** trabaja **una etapa a la vez**. No leas toda la documentación al inicio; la sección 6 dice qué necesita cada
etapa.

---

## 2. Estado actual

| Parte | Estado al 12 de diciembre de 2026 |
|---|---|
| Backend | Terminado para esta versión, con 221 pruebas que pasaban en su última revisión. Corre en local |
| Documentación del frontend | Completa: documentos 01 a 05, sistema de diseño y 8 flujos de pantallas (77 pantallas) |
| **Código de la app** | **No existe**, en ninguna rama (tampoco en `feat-frontend`). `michi-pey-app/` solo tiene `docs/`. `michi-pey-lib/` está vacío y no se usa |
| Railway | No se ha instalado nada. Todo se prueba en local |
| Rama de trabajo | `TestPablo`. `develop` y `main` están atrasadas |

**Cambios sin subir:** al escribir este relevo, los documentos 05 y 06, las correcciones de los documentos 01, 03 y 04,
las pantallas 2.16 a 2.18 y dos reglas nuevas de la guía 11 **solo estaban en la computadora**. Para comprobar que tu
copia está completa, deben cumplirse las tres:

- Existe `michi-pey-app/docs/05-arquitectura-frontend.md`.
- La guía 11, §5.3, tiene una regla 7 sobre el refresh sin respuesta.
- La guía 11, §6.4, dice que el QR puede tardar hasta 60 segundos.

Si falta alguna, **detente y avisa a la persona**: no reconstruyas esos documentos.

---

## 3. Reglas que no se negocian

Las puso el equipo. Aplican en toda sesión.

| # | Regla |
|---|---|
| 1 | **Git lo maneja la persona.** Nada de commits, push, merges ni cambios de rama |
| 2 | **No modifiques `michi-pey-backend/`.** El backend manda y la app se adapta. Si algo no encaja, anótalo en el [documento 03](03-diferencias-contrato-front-back.md) como D26, D27… y pregunta |
| 3 | **No abras, imprimas ni copies** archivos `*.env`, llaves, contraseñas ni tokens. No toques `provision/db.env` |
| 4 | La app no tiene secretos y **nunca** llama a Pey |
| 5 | Tokens solo en `flutter_secure_storage`. Nunca en registros |
| 6 | **Ningún identificador (UUID) en pantalla**, ni en mensajes de error |
| 7 | Lenguaje sencillo: lo usa personal de un restaurante, no técnicos |
| 8 | Solo las librerías del [documento 01](01-decisiones-tecnicas-frontend.md), §7. Para agregar otra, pregunta |
| 9 | No inventes pantallas, menús ni estados que no estén en los wireframes |
| 10 | Un solo tipo de usuario. No propongas roles |
| 11 | Identificadores del código en inglés; textos de pantalla y conversación con la persona en español |
| 12 | Reporta lo que de verdad probaste. Si algo no se pudo comprobar, dilo |

Si dos documentos se contradicen, el orden de prioridad está en el
[documento 04](04-instrucciones-agente-frontend.md), sección 1. Primero manda la
[guía 11](../../michi-pey-backend/docs/11-consumo-api-frontend.md).

---

## 4. El backend en una página

**Qué hace:** divide una cuenta entre 1 y 20 personas y cobra a cada una con su propio código QR de CoDi. Quien paga no
tiene cuenta en MichiPey: solo usa la app de su banco.

**Con qué:** .NET 10, PostgreSQL 18 y RabbitMQ. Son dos procesos: la **API** atiende a la app; el **Worker** procesa los
avisos de Pey y los vencimientos.

### 4.1 Cómo se confirma un pago

```text
App ── pide QR ──► API ── crea código ──► Pey
App ◄─ qrString ── API
Cliente paga en su banco ──► Pey ── webhook ──► API ──► RabbitMQ ──► Worker guarda el pago
App ◄── aviso en vivo (SSE) con la cuenta completa ── API
```

De aquí salen casi todas las reglas de la app:

- **Solo el backend sabe si alguien pagó.** La app nunca marca "Pagado" por su cuenta.
- **Pey no avisa de pagos rechazados.** No existe un evento "pago fallido": lo dice la persona con "¿No pasó el pago?".
- **Pey no puede anular un código.** Nunca escribas "el código anterior ya no sirve".
- Si un aviso de Pey se pierde, el Worker lo consulta cada 60 s. Un pago puede tardar en aparecer y no es un error.

### 4.2 Estados

| Objeto | Estados |
|---|---|
| Cuenta | `OPEN` → `SETTLED` (pagaron todos), `CLOSED` (se cerró con pendientes) o `CANCELLED` (nadie había pagado). Los tres últimos son definitivos |
| Persona | `PENDING` → `PAID` |
| QR | Uno activo por persona. Vive 20 minutos. Entre dos códigos de la misma persona pasan al menos 15 segundos |

### 4.3 Números que importan

| Tema | Valor |
|---|---|
| Access token / refresh token | 15 minutos / 7 días, de un solo uso |
| Mínimo por persona | 1 persona: $0.01 · 2 a 5: $10.00 · 6 a 20: $20.00 |
| Contraseña | 12 a 128 caracteres |
| Pausa por contraseñas incorrectas | 5 intentos en 15 minutos → 5 minutos de espera en ese teléfono |
| `PING` del aviso en vivo | Cada 20 s. Sin nada en 45 s, reconectar |
| Pagos por revisar | Últimos 7 días, máximo 50 |

### 4.4 Cinco trampas

| # | Trampa | Consecuencia |
|---|---|---|
| 1 | Enviar un refresh token que ya pudo haber llegado | Cierra la sesión en **todos** los teléfonos del usuario |
| 2 | Repetir `POST /api/bills` tras un error de red | Cobro duplicado |
| 3 | Cortar la petición del QR antes de 60 s | Puede quedar en Pey un código que nadie registró |
| 4 | Mandar un campo que no está en el contrato | `400` |
| 5 | Un encabezado con acentos o símbolos (`X-Device-Name`) | `400` |

El detalle y la solución de las tres primeras están en el [documento 05](05-arquitectura-frontend.md), 5.2, 5.4 y 5.5.

---

## 5. Decisiones cerradas

El equipo ya las tomó. **No las vuelvas a proponer.**

| Decisión | Detalle |
|---|---|
| Librerías DF1 a DF13 | Documento 01, §7, con versiones. Flutter 3.50 o superior |
| `material_ui` en lugar de `flutter/material.dart` | El segundo está obsoleto desde Flutter 3.47 |
| Registro abierto y cuentas aisladas | Cada usuario solo ve los cobros que él creó; los demás responden `404` |
| Una sola cuenta bancaria para todos | Sin selector de banco ni CLABE |
| Sin "Olvidé mi contraseña" | La restablece quien administra MichiPey |
| Frase "sin comisiones" | Confirmada |
| Solo QR CoDi | Sin notificaciones *push* |
| Sin estado "Validando pago" y sin logotipo sobre el QR | Documento 03, D22 y D25 |
| Refresh estricto | El backend no tolerará repetir uno cuya respuesta se perdió |
| Arquitectura AF1 a AF14 | Documento 05, §1 |

---

## 6. Qué leer en cada etapa

Las etapas son las del documento 05, §15. Lee solo las secciones indicadas, y de los wireframes, solo el PNG del flujo en
que trabajes (`high-fidelity-wireframes/`).

| Etapa | Documento 05 | Guía 11 | Además |
|---|---|---|---|
| **Siempre** | 1, 2 y 3 | — | Este documento |
| 1 · Proyecto y tema | 4, 11 | 1, 2 | [`michi-pey-design.md`](michi-pey-design.md) completo · documento 01, §7 · flujo 02 como referencia visual |
| 2 · Núcleo | 5, 6, 10, 12, 14 | 3, 4, 5.1, 5.3 | — |
| 3 · Sesión | 7, 8 | 5.2 a 5.5, 5.8, 5.9 | Flujos 01, 07 y 08 |
| 4 · Crear cobro | 5.5, 8, 10.1 | 4.2, 6.2 | Flujo 02 |
| 5 · QR y aviso en vivo | 9 | 6.3, 6.4, 7, 8 | Flujos 02 y 04 (4.5) |
| 6 · Retomar, cancelar y cerrar | 9.3, 13 | 6.5 a 6.7 | Flujo 06 |
| 7 · Reparto personalizado | 10.1, 11.3 | 4.2, 6.2 | Flujo 03 |
| 8 · Lo demás | 13 | 5.6, 5.7, 6.8 | Flujos 01, 04, 05, 06 y 07 |
| 9 · Entrega | 12, 14 | 9 | Documento 03, §7 |

El [documento 02](02-requerimientos-api-backend.md) es histórico: no hace falta leerlo para programar.

---

## 7. Preparar la computadora

En la computadora donde se escribió este relevo, Flutter, Dart, Java y `adb` **no estaban en el PATH**. Comprueba la tuya
antes de la etapa 1.

| Se necesita | Para |
|---|---|
| Flutter 3.50 o superior, canal estable (las librerías se comprobaron con 3.50.3) | Todo |
| Android Studio con el SDK y un emulador, o un teléfono con depuración USB | Correr la app desde la etapa 1 |
| Docker Desktop y Vagrant | Levantar el backend local desde la etapa 3 |

```bash
flutter doctor
```

Pide permiso a la persona antes de instalar algo.

**Crear el proyecto:** en `michi-pey-app/`, sin borrar `docs/`, solo para Android y con el nombre de paquete `michi_pey`.
El identificador de la aplicación (por ejemplo, `mx.dominio.michipey`) no se puede cambiar después de publicarla:
**pregúntalo**.

**Recursos que hay que traer:**

- Logo: copiar `docs/michipey_logo.svg` a `assets/svg/`.
- Fuentes estáticas `.ttf` de Google Fonts, sin cambiarles el nombre, a `assets/fonts/`, con sus licencias:

| Familia | Pesos |
|---|---|
| Fredoka | Medium, SemiBold |
| Plus Jakarta Sans | SemiBold, Bold |
| Nunito | Regular, Medium, SemiBold |
| JetBrains Mono | Medium, SemiBold |

---

## 8. Probar contra el backend local

La persona prepara el backend una vez con la [guía 09](../../michi-pey-backend/docs/09-guia-pruebas-manuales.md), parte
A: incluye llenar un archivo de configuración con contraseñas, y eso **no lo hace el agente**.

Los comandos de `vagrant` se corren **desde `michi-pey-backend/`**: el `Vagrantfile` de la raíz del repositorio es de un
entorno anterior. Dentro del contenedor (`vagrant ssh`), en dos terminales:

```bash
bash /vagrant/scripts/run-api.sh
```

```bash
bash /vagrant/scripts/run-worker.sh
```

| Desde | Dirección |
|---|---|
| Windows, para comprobar | `http://127.0.0.1:48080/health/ready` responde `Healthy` |
| Emulador de Android | `--dart-define=API_BASE_URL=http://10.0.2.2:48080` |
| Teléfono físico | El túnel de ngrok (guía 11, §1) |

**Qué se puede probar sin cuenta de Pey:**

| Función | Sin llave de Pey |
|---|---|
| Registro, login, términos, perfil, pausa por contraseñas | Sí |
| Crear, listar, cancelar y ver cobros; avisos en vivo | Sí |
| Pedir un QR | **No**: responde `503 PEY_NOT_CONFIGURED`. Sirve para probar la pantalla 2.7 |
| Cerrar con pendientes y pagos por revisar | Sí, simulando el pago en la base local (guía 09, B8) |
| QR vigente, pago y vencimiento reales | Necesitan la llave de prueba de un desarrollador y el túnel (guía 09, D y E) |

Mientras tanto, las pantallas del QR se prueban con los JSON de ejemplo de la guía 11 y `MockClient`.

---

## 9. Pendientes

| Tema | Quién | ¿Detiene el código? |
|---|---|---|
| Subir los cambios y llevar `TestPablo` a `develop` y `main` | Persona | **Sí**, si la otra cuenta usa otra copia del repositorio |
| Confirmar que nadie más esté programando ya la app | Persona | Sí |
| Identificador de la aplicación Android | Persona | Solo al crear el proyecto |
| Aprobar el texto legal de los términos | Equipo | No: usa el borrador de la guía 11, §5.9 |
| Los puntos abiertos del documento 05, §16 | Equipo | No: usa la columna "Por ahora" |
| Instalar Railway con el manual 10 | Equipo | No, hasta la etapa 9 |
| Escanear un QR con la app de un banco y pagar $0.01 | Persona | No, hasta la etapa 9 |

---

## 10. Bitácora del relevo

El agente la actualiza al terminar cada etapa, para que la siguiente sesión sepa dónde quedó. Una etapa está terminada
solo si cumple su condición del documento 05, §15.

| Etapa | Estado | Qué se probó y cómo | Qué falta o quedó distinto |
|---|---|---|---|
| 1 · Proyecto y tema | Sin empezar | — | — |
| 2 · Núcleo | Sin empezar | — | — |
| 3 · Sesión | Sin empezar | — | — |
| 4 · Crear cobro | Sin empezar | — | — |
| 5 · QR y aviso en vivo | Sin empezar | — | — |
| 6 · Retomar, cancelar y cerrar | Sin empezar | — | — |
| 7 · Reparto personalizado | Sin empezar | — | — |
| 8 · Lo demás | Sin empezar | — | — |
| 9 · Entrega | Sin empezar | — | — |
