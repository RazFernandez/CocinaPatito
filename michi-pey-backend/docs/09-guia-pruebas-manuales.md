# Guía de pruebas manuales del backend en local

Cómo probar a mano la API, el Worker, la base, los eventos en vivo y los webhooks en su computadora.

| Parte | Qué prueba | ¿Necesita API key de Pey? | Tiempo |
|---|---|---|---|
| [A](#a-preparación) | Preparación | No | 15 min la primera vez |
| [B](#b-flujo-sin-pey) | Login, cuentas, reparto, validaciones, SSE, cancelación, cierre y contraseña olvidada | No | 20 min |
| [C](#c-webhooks-sin-pey) | Firma, duplicados y rechazo de webhooks | No | 5 min |
| [D](#d-flujo-completo-con-pey) | **Flujo completo**: QR real, pago y webhook real por ngrok | Sí | 15 min |
| [E](#e-casos-de-pago-y-vencimiento) | QR repetido, vencimiento y webhook perdido | Sí | 30 min |
| [F](#f-revisar-por-dentro) | Base, RabbitMQ, ngrok y logs | No | — |

Todos los comandos con etiqueta `bash` se escriben **dentro del contenedor** (`vagrant ssh`). Los de PowerShell se
escriben en Windows, en la carpeta `michi-pey-backend`.

---

## A. Preparación

### A1. Primera vez

1. Abran Docker Desktop (no enciendan ningún contenedor desde ahí). Si el contenedor viejo `cocinapatito-dev` está
   encendido, deténganlo: usa los mismos puertos.
2. Copien la plantilla y llénenla:

   ```powershell
   copy provision\michipey.env.example provision\michipey.env
   ```

   Para las partes A, B y C, sin cuenta de Pey, basta con esto:

   | Variable | Valor |
   |---|---|
   | `DB_OWNER_PASSWORD`, `DB_APP_PASSWORD`, `RABBITMQ_APP_PASSWORD` | Contraseñas propias, de 16 caracteres o más |
   | `DEV_STAFF_EMAIL`, `DEV_STAFF_DISPLAY_NAME`, `DEV_STAFF_PASSWORD` | Su usuario de prueba; contraseña de 12 caracteres o más |
   | `PEY_BANK_ACCOUNT_ID` | `PRUEBA-LOCAL` (texto ficticio: sin una cuenta receptora no se pueden crear cuentas) |
   | `PEY_WEBHOOK_SECRET` | Un secreto ficticio con el formato correcto; lo genera el comando de abajo |
   | `PEY_API_KEY`, `NGROK_AUTHTOKEN`, `NGROK_DOMAIN` | Vacíos por ahora |

   ```powershell
   $b = New-Object byte[] 24
   [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
   "whsec_" + [Convert]::ToBase64String($b)
   ```

3. Creen el contenedor e instalen las dependencias:

   ```powershell
   vagrant up --provider=docker
   ```

   ```powershell
   vagrant ssh -c "bash /vagrant/provision/bootstrap.sh"
   ```

   Debe terminar en `Bootstrap finished`. Si falla, el log está en `.logs\`.

### A2. Cada día

```powershell
vagrant up
```

La guía usa hasta cinco terminales, cada una con un número fijo. En todas entran primero con `vagrant ssh`. Las
terminales 1 a 3 se abren siempre; la 4 y la 5, solo en las partes que las piden.

| Terminal | Se abre | Comando | Está lista cuando… |
|---|---|---|---|
| 1 · API | Siempre | `bash /vagrant/scripts/run-api.sh` | `curl` de A3 responde `Healthy` |
| 2 · Worker | Siempre | `bash /vagrant/scripts/run-worker.sh` | aparece `Application started` |
| 3 · Pruebas | Siempre | Ninguno al abrirla. Aquí pegan los atajos de A4 y escriben los comandos de la guía | después de pegar A4 |
| 4 · ngrok | Partes D y E, y la carpeta 6 de Postman (pagos reales) | `bash /vagrant/scripts/tunnel.sh` | aparece la URL `https://…ngrok-free.dev` (D2) |
| 5 · Avisos en vivo (SSE) | Partes B5 y D3 | los atajos de A4 y el `curl -N` de B5 | llega el primer `SNAPSHOT` |

- La API, el Worker y ngrok se quedan ocupados mientras corren. Se detienen con `Ctrl+C`.
- Si cambian código o `michipey.env`, detengan la API y el Worker y vuelvan a iniciarlos. ngrok no necesita reinicio.
- Las partes B y C y las carpetas 1 a 5 de Postman no necesitan ngrok: todo pasa dentro del contenedor.

### A3. Revisar que todo responde

```bash
sudo michipey-services status
curl -s http://127.0.0.1:8080/health/ready; echo
```

Esperado: PostgreSQL y RabbitMQ encendidos, y `Healthy`. Desde el navegador de Windows la API está en el puerto
**48080**: <http://127.0.0.1:48080/health/ready>. Dentro del contenedor sigue siendo el 8080.

### A4. Atajos para esta guía

En la terminal 3 de A2 (la de pruebas, no la de la API ni la del Worker), copien el bloque completo y péguenlo.

- **No imprime nada y es normal.** Solo crea cuatro comandos nuevos que usan las demás secciones: `api`, `login`,
  `webhook` y `sql`. Por ejemplo, en B1 escriben `login` en lugar de armar el `curl` de inicio de sesión.
- Para comprobar que quedaron, escriban `declare -F api login webhook sql`: deben salir los cuatro nombres.
- Solo existen en esa terminal. Si la cierran o abren otra, vuelvan a pegar el bloque.
- Los secretos se leen dentro de un paréntesis `( … )`, así que no quedan en su sesión ni en el historial.

```bash
API=http://127.0.0.1:8080
TOKEN=""
# Identificador de instalación de esta terminal, como el que genera la app (encabezado X-Device-Id)
DEVICE=$(cat /proc/sys/kernel/random/uuid)

# api METODO RUTA [JSON]  -> muestra el código HTTP y la respuesta; la guarda en $BODY
api() {
  local out
  out=$(curl -sS -X "$1" "$API$2" -H "Authorization: Bearer $TOKEN" \
    ${3:+-H "Content-Type: application/json" -d "$3"} -w '\n%{http_code}')
  STATUS="${out##*$'\n'}"; BODY="${out%$'\n'*}"
  echo "HTTP $STATUS"
  if [[ -n "$BODY" ]]; then jq . <<<"$BODY" 2>/dev/null || echo "$BODY"; fi
}

# login -> usa DEV_STAFF_EMAIL y DEV_STAFF_PASSWORD de michipey.env; guarda $TOKEN y $REFRESH
login() {
  local out
  out=$( source /vagrant/scripts/lib/common.sh; load_env_file "$MICHIPEY_ENV_FILE"
         jq -n '{email: env.DEV_STAFF_EMAIL, password: env.DEV_STAFF_PASSWORD}' |
         curl -sS "$API/api/auth/login" -H "Content-Type: application/json" \
           -H "X-Device-Id: $DEVICE" -H "X-Device-Name: Terminal de pruebas" -d @- )
  TOKEN=$(jq -r '.accessToken // empty' <<<"$out"); REFRESH=$(jq -r '.refreshToken // empty' <<<"$out")
  if [[ -n "$TOKEN" ]]; then
    echo "Sesión de $(jq -r .displayName <<<"$out"), vence $(jq -r .accessTokenExpiresAt <<<"$out")"
  else
    echo "$out"
  fi
}

# webhook ID CUERPO [SEGUNDOS] [SECRETO] -> manda un webhook firmado como lo haría Pey
webhook() {
  ( source /vagrant/scripts/lib/common.sh; load_env_file "$MICHIPEY_ENV_FILE"
    secreto="${4:-$PEY_WEBHOOK_SECRET}"; ts=$(( $(date +%s) + ${3:-0} ))
    llave=$(printf '%s' "${secreto#whsec_}" | base64 -d | od -An -tx1 | tr -d ' \n')
    firma=$(printf '%s' "$1.$ts.$2" |
      openssl dgst -sha256 -mac HMAC -macopt "hexkey:$llave" -binary | base64 -w0)
    curl -sS "$API/webhooks/pey" -H "Content-Type: application/json" -H "webhook-id: $1" \
      -H "webhook-timestamp: $ts" -H "webhook-signature: v1,$firma" -d "$2" -w 'HTTP %{http_code}\n' )
}

# sql CONSULTA -> consulta directa a la base, como administrador local del contenedor
sql() { sudo -u postgres psql -d michipey -c "$1"; }
```

---

## B. Flujo sin Pey

### B1. Sesión

```bash
api GET /api/auth/me
```

Esperado: `HTTP 401` (todavía no hay sesión).

```bash
login
api GET /api/auth/me
```

Esperado: `Sesión de …` y `HTTP 200` con su nombre y `termsAccepted`. El token dura 15 minutos; si algo empieza a
responder 401, vuelvan a ejecutar `login`.

Los usuarios creados con `seed-staff` empiezan **sin** términos aceptados (`"termsAccepted": false`) y todo lo demás
responde `403 TERMS_ACCEPTANCE_REQUIRED`. Acéptenlos una vez:

```bash
api GET /api/bank-accounts
api POST /api/auth/me/terms '{"accepted":true}'
api GET /api/bank-accounts
```

Esperado: `HTTP 403` con `TERMS_ACCEPTANCE_REQUIRED` (solo si aún no los aceptaban), `HTTP 200` con
`"termsAccepted": true` y `HTTP 200` con la lista. Aceptar otra vez responde `200` y no cambia nada.

### B2. Crear una cuenta en partes iguales

```bash
api POST /api/bills '{"title":"Mesa 4","totalAmount":1000,"currencyCode":"MXN",
  "splitMethod":"EQUAL","participants":[{},{"label":"Ana"},{}]}'
BILL=$(jq -r .id <<<"$BODY"); P1=$(jq -r '.participants[0].id' <<<"$BODY")
```

Esperado: `HTTP 201`, `status: OPEN`, partes `333.34`, `333.33` y `333.33`, nombres `Persona 1`, `Ana` y `Persona 3`.

```bash
api GET /api/bills/$BILL
```

Esperado: `HTTP 200` con la misma cuenta.

### B3. Crear una cuenta con montos distintos

```bash
api POST /api/bills '{"title":"Mesa 5","totalAmount":300,"splitMethod":"CUSTOM",
  "participants":[{"label":"Luis","amount":120.50},{"amount":179.50}]}'
```

Esperado: `HTTP 201` con `120.50` y `179.50`. Si no mandan `currencyCode`, se usa `MXN`.

### B4. Validaciones

Peguen un caso a la vez. El comentario dice lo que deben ver.

```bash
# Los montos no suman el total -> 422 SHARES_DO_NOT_MATCH_TOTAL
api POST /api/bills '{"title":"x","totalAmount":300,
  "splitMethod":"CUSTOM","participants":[{"amount":100},{"amount":100}]}'
```

```bash
# Menos del mínimo por persona (7 personas, $100) -> 422 SHARE_BELOW_MINIMUM
api POST /api/bills '{"title":"x","totalAmount":100,
  "splitMethod":"EQUAL","participants":[{},{},{},{},{},{},{}]}'
```

```bash
# Cero personas -> 422 INVALID_PARTICIPANT_COUNT
api POST /api/bills '{"title":"x","totalAmount":100,
  "splitMethod":"EQUAL","participants":[]}'
```

```bash
# Moneda no admitida -> 422 UNSUPPORTED_CURRENCY
api POST /api/bills '{"title":"x","totalAmount":100,"currencyCode":"USD",
  "splitMethod":"EQUAL","participants":[{}]}'
```

```bash
# Campo que no existe -> 400
api POST /api/bills '{"title":"x","totalAmount":100,
  "splitMethod":"EQUAL","participants":[{}],"status":"SETTLED"}'
```

```bash
# Cuenta que no existe -> 404
api GET /api/bills/00000000-0000-0000-0000-000000000000
```

```bash
# QR sin API key de Pey -> 503 PEY_NOT_CONFIGURED
api POST /api/bills/$BILL/participants/$P1/qr
```

### B5. Eventos en vivo (SSE) y cancelación

Abran la **terminal 5** (avisos en vivo, ver A2): `vagrant ssh`, peguen los atajos de A4 y ejecuten `login`. Escriban
el `id` de la cuenta que les dio B2 (en la terminal 3, `echo $BILL`):

```text
curl -N -H "Authorization: Bearer $TOKEN" http://127.0.0.1:8080/api/bills/ID_DE_LA_CUENTA/events
```

Esperado: de inmediato un `SNAPSHOT` con la cuenta, y un `PING` cada 20 s sin cambios. Ahora, en la terminal 3:

```bash
api POST /api/bills/$BILL/cancel
api POST /api/bills/$BILL/cancel
```

Esperado: la primera vez `HTTP 204`, y en la terminal 5 aparece `BILL_CANCELLED` y el flujo se cierra. La segunda
vez `HTTP 409` `BILL_NOT_OPEN`. El evento pasa por RabbitMQ, así que esto también
prueba la mensajería; la primera vez después de iniciar la API tarda unos segundos.

### B6. Renovar y cerrar la sesión

```bash
VIEJO=$REFRESH
api POST /api/auth/refresh "{\"refreshToken\":\"$VIEJO\"}" >/dev/null
echo "HTTP $STATUS"; TOKEN=$(jq -r .accessToken <<<"$BODY"); REFRESH=$(jq -r .refreshToken <<<"$BODY")
api POST /api/auth/refresh "{\"refreshToken\":\"$VIEJO\"}"
api POST /api/auth/refresh "{\"refreshToken\":\"$REFRESH\"}"
```

Esperado: `200`, `401` (un refresh no se puede usar dos veces) y `401` (al detectar la reutilización se cierran todas
las sesiones del usuario). Para cerrar sesión de forma normal:

```bash
login
api POST /api/auth/logout "{\"refreshToken\":\"$REFRESH\"}"
```

Esperado: `HTTP 204`. Logout cierra solo la sesión de este "teléfono" (`$DEVICE`).

### B7. Pausa por contraseñas incorrectas (solo en este teléfono)

Cinco contraseñas incorrectas para un correo desde el mismo `X-Device-Id` pausan 5 minutos **ese** teléfono para
**ese** correo. No cierra ninguna sesión y otro teléfono entra normal (guía 11, 5.8).

```bash
intento() {  # intento CORREO CONTRASEÑA ID-DE-TELÉFONO
  curl -sS "$API/api/auth/login" -H "Content-Type: application/json" -H "X-Device-Id: $3" \
    -d "{\"email\":\"$1\",\"password\":\"$2\"}" -o /dev/null -w 'HTTP %{http_code}\n'
}
for i in 1 2 3 4 5 6; do intento nadie@example.com incorrecta-123 "$DEVICE"; done
curl -sS "$API/api/auth/login" -H "Content-Type: application/json" -H "X-Device-Id: $DEVICE" -i \
  -d '{"email":"nadie@example.com","password":"incorrecta-123"}' | grep -iE '^retry-after|code'
intento nadie@example.com incorrecta-123 "$(cat /proc/sys/kernel/random/uuid)"
login
```

Esperado: cinco `HTTP 401` y después `HTTP 429`; el encabezado `Retry-After` y `"code":"LOGIN_TEMPORARILY_LOCKED"`
con `retryAfterSeconds` (300 o menos); desde otro teléfono, `HTTP 401` (no está en pausa); y `login` con su usuario
funciona, porque la pausa es por correo y teléfono. La pausa también aplica a correos que no existen, para no revelar
cuáles tienen cuenta.

```bash
sql "SELECT count(*) AS fallidos FROM michipey.login_failure
     WHERE failed_at > now() - interval '15 minutes';"
sql "SELECT device_label, created_at, last_seen_at, revoked_at
     FROM michipey.staff_session ORDER BY created_at DESC LIMIT 3;"
```

Esperado: los intentos guardados (correo e identificador solo como HMAC) y sus sesiones con la etiqueta
`Terminal de pruebas`.

### B8. Cerrar un cobro con pendientes y pagos por revisar

Cerrar necesita al menos un pago. Sin Pey, se simula en la base **local**: Ana debía $50 y "pagó" $60.

```bash
api POST /api/bills '{"title":"Mesa 7","totalAmount":100,"splitMethod":"EQUAL",
  "participants":[{"label":"Ana"},{"label":"Luis"}]}' >/dev/null
CIERRE=$(jq -r .id <<<"$BODY"); ANA=$(jq -r '.participants[0].id' <<<"$BODY")
LUIS=$(jq -r '.participants[1].id' <<<"$BODY")
api POST /api/bills/$CIERRE/close
sql "UPDATE michipey.bill_participant SET status='PAID', paid_at=now() WHERE id='$ANA';
  INSERT INTO michipey.codi_qr_attempt (id, participant_id, pey_codi_qr_id, encryption_key_version,
    amount_requested, pey_num_ref, status, issued_at, expires_at, burned_at)
  VALUES (uuidv7(), '$ANA', 'prueba-$ANA', 1, 50, '0000001', 'PAID',
    now(), now() + interval '20 min', now());
  INSERT INTO michipey.payment (id, codi_qr_attempt_id, source, pey_transaction_id, currency_code,
    amount, paid_at, is_unexpected, unexpected_reason)
  SELECT uuidv7(), id, 'RECONCILIATION', 'prueba-$ANA', 'MXN', 60, now(), true, 'OVERPAID'
  FROM michipey.codi_qr_attempt WHERE participant_id='$ANA';"
api POST /api/bills/$CIERRE/close
api GET /api/bills/$CIERRE
api POST /api/bills/$CIERRE/participants/$LUIS/qr
api GET /api/payments/alerts
```

| Llamada | Esperado |
|---|---|
| 1. Cerrar sin pagos | `HTTP 409` `BILL_HAS_NO_PAYMENTS` |
| 2. Cerrar con un pago | `HTTP 204`; quien tenga abierto el SSE recibe `BILL_CLOSED` y el flujo se cierra |
| 3. Ver la cuenta | `"status": "CLOSED"`, `closedAt` con fecha, `paidAmount` 50 y `pendingAmount` 50 |
| 4. Pedir el QR de Luis | `HTTP 409` `BILL_NOT_OPEN` |
| 5. Pagos por revisar | El pago de Ana: `"reason": "OVERPAID"`, `amountPaid` 60 y `amountExpected` 50 |

Cada usuario solo ve los pagos por revisar de sus cuentas, de los últimos 7 días.

### B9. Contraseña olvidada

La app no tiene "Olvidé mi contraseña"; quien administra MichiPey pone una nueva:

```bash
bash /vagrant/scripts/reset-staff-password.sh
```

Pide el correo y la contraseña nueva dos veces (no se ve al escribirla). Esperado: `Password changed …; every session
of that user was closed`. La contraseña anterior deja de servir y los teléfonos de ese usuario vuelven al login. Con un
correo que no existe dice `No active staff user has that e-mail` y no cambia nada.

Háganlo con un usuario de prueba (por ejemplo, uno registrado con la carpeta 7 de Postman). Si cambian la del usuario
de `DEV_STAFF_EMAIL`, actualicen también `DEV_STAFF_PASSWORD` en `michipey.env` o `login` dejará de funcionar.

---

## C. Webhooks sin Pey

Simulan el aviso que manda Pey, firmado con el `PEY_WEBHOOK_SECRET` local.

```bash
CUERPO='{"type":"codi.qr.payment_received","transactionId":"tx-prueba","codiQrId":"qr-prueba",
  "amount":10,"datePaid":1764460800}'
ID=msg-$(date +%s)
webhook $ID "$CUERPO"
webhook $ID "$CUERPO"
webhook otro-$ID "$CUERPO" -600
webhook malo-$ID "$CUERPO" 0 whsec_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
```

| Llamada | Esperado |
|---|---|
| 1. Firma correcta | `HTTP 200`, y en la terminal de la API `accepted (new: True)` |
| 2. El mismo `webhook-id` otra vez | `HTTP 200`, `accepted (new: False)`; no se guarda dos veces |
| 3. Fecha de hace 10 minutos | `HTTP 401` `INVALID_SIGNATURE` |
| 4. Firmado con otro secreto | `HTTP 401` `INVALID_SIGNATURE` |

```bash
sql "SELECT provider_message_id, event_type, status, last_error
  FROM michipey.webhook_event ORDER BY received_at DESC LIMIT 5"
sql "SELECT count(*) AS pagos FROM michipey.payment"
```

Esperado: una sola fila nueva y **ningún pago**. Un webhook por sí solo nunca marca a nadie como pagado: el Worker lo
confirma antes con Pey. Sin API key no puede confirmarlo, así que el Worker registra
`PeyException: … ApiKey is not configured`, la fila se queda en `RECEIVED` y el mensaje pasa a la cola
`wolverine-dead-letter-queue`. Es lo correcto.

---

## D. Flujo completo con Pey

> Usa dinero real. Prueben con **una persona y $0.01**.

### D1. Configuración (una sola vez por desarrollador)

1. En el portal de Pey ([portal.mipey.mx](https://portal.mipey.mx) → Desarrollador) obtengan su API key y el
   `bankAccountId` de la cuenta que recibe (con CoDi activo). Cada desarrollador usa **su propia** API key, porque Pey
   acepta una sola URL de webhook por key.
2. En [dashboard.ngrok.com](https://dashboard.ngrok.com) obtengan su authtoken y su dominio gratuito fijo.
3. Llenen en `provision\michipey.env`: `PEY_API_KEY`, `PEY_BANK_ACCOUNT_ID`, `NGROK_AUTHTOKEN` y `NGROK_DOMAIN`.
4. En el portal de Pey, en el webhook de esa API key, registren `https://<NGROK_DOMAIN>/webhooks/pey` y copien el
   secreto `whsec_…` a `PEY_WEBHOOK_SECRET` (reemplaza al ficticio).
5. Apliquen los cambios y reinicien la API y el Worker:

   ```powershell
   vagrant ssh -c "bash /vagrant/provision/bootstrap.sh"
   ```

   Las cuentas creadas antes con `PRUEBA-LOCAL` conservan esa cuenta receptora ficticia. Para esta parte creen
   cuentas nuevas.

### D2. Abrir el túnel

Abran la **terminal 4** (ngrok, ver A2) con `vagrant ssh` y ejecuten:

```text
bash /vagrant/scripts/tunnel.sh
```

Para revisar que Internet llega a su API, en PowerShell (cambien el dominio):

```powershell
curl.exe -s -X POST https://SU-DOMINIO.ngrok-free.dev/webhooks/pey -d "{}"
```

Esperado: un JSON con `INVALID_SIGNATURE`. Significa que el túnel funciona y que la API rechaza lo que no viene firmado.

### D3. Crear, emitir y pagar

Con los atajos de A4 en la terminal 3:

```bash
login
api POST /api/bills '{"title":"Prueba","totalAmount":0.01,"splitMethod":"EQUAL","participants":[{}]}'
BILL=$(jq -r .id <<<"$BODY"); P1=$(jq -r '.participants[0].id' <<<"$BODY")
```

En la terminal 5 dejen abierto el SSE de esa cuenta (igual que en B5). Luego, en la terminal 3:

```bash
api POST /api/bills/$BILL/participants/$P1/qr
QR=$(jq -r .qrString <<<"$BODY")
```

Esperado: `HTTP 201` con `qrString` y `expiresAt` a 20 minutos, y `QR_ISSUED` en el SSE.

Para dibujar el QR en la terminal (`qrencode` se instala una vez; se pierde con `vagrant destroy`):

```bash
sudo apt-get update -qq && sudo apt-get install -y -qq qrencode >/dev/null
printf '%s' "$QR" | qrencode -t ANSIUTF8
```

Escanéenlo con la opción de **CoDi** de la app de su banco y paguen. Si la letra de la terminal es muy grande y no cabe,
redúzcanla con `Ctrl` + `-`. No peguen el texto del QR en generadores de Internet.

### D4. Qué deben ver

| Dónde | Esperado |
|---|---|
| Inspector de ngrok, <http://127.0.0.1:44040> | `POST /webhooks/pey` con respuesta 200 |
| Terminal 1 (API) | `Pey webhook … accepted (new: True)` |
| Terminal 2 (Worker) | `Webhook … processed (new payment: True, counts as paid: True, flagged: none)` |
| SSE | `BILL_SETTLED` y el flujo se cierra. Con varias personas, `PARTICIPANT_PAID` por cada una, y `BILL_SETTLED` con la última |
| API | Lo siguiente |

```bash
api GET /api/bills/$BILL
sql "SELECT source, amount, unexpected_reason, paid_at
  FROM michipey.payment ORDER BY created_at DESC LIMIT 3"
```

Esperado: cuenta `SETTLED`, persona `PAID`, `pendingAmount` en 0, sin QR activo, y un solo pago sin `unexpected_reason`.
Normalmente `source = WEBHOOK`. Si la revisión de cada 60 s del Worker llega antes que el webhook, dice `RECONCILIATION` y
el Worker registra `new payment: False` al procesar el webhook: también es correcto, el pago no se duplica.

---

## E. Casos de pago y vencimiento

| Caso | Cómo probarlo | Esperado |
|---|---|---|
| QR pedido muy rápido | Emitan un QR y vuelvan a pedirlo antes de 15 s | 429 `QR_REQUESTED_TOO_SOON` con `retryAfterSeconds` |
| QR reemplazado | Pídanlo de nuevo después de 15 s | 201 con otro `attemptId`; el anterior queda `REPLACED` y sin su texto, pero Pey no lo anula: el Worker lo sigue revisando |
| Pago de un QR reemplazado | Guarden el primer QR, pidan otro y paguen **el primero** | La persona queda `PAID` y el segundo QR se cancela |
| Cerrar con pagos | Cuenta de 2 personas con un pago hecho, y `api POST /api/bills/$BILL/close` | 204; la cuenta queda `CLOSED` |
| Cancelar con pagos | Cuenta de 2 personas con un pago hecho, y `api POST /api/bills/$BILL/cancel` | 409 `BILL_HAS_PAYMENTS` |
| QR de quien ya pagó | En esa misma cuenta, pidan el QR de la persona pagada | 409 `PARTICIPANT_ALREADY_PAID` |
| Vencimiento | Ver abajo | `QR_EXPIRED` en el SSE; el intento queda `EXPIRED` y sin su texto |
| Webhook perdido | Detengan `tunnel.sh` en la terminal 4 (`Ctrl+C`), paguen y esperen hasta 60 s (el Worker sigue encendido) | El Worker encuentra el pago: `source = RECONCILIATION` |

Con 2 personas el mínimo es $10 por persona: estas pruebas mueven $10 o más.

**Vencimiento sin esperar 20 minutos.** Detengan la API y el Worker, e inícienlos, cada uno en su terminal (1 y 2), con 6 minutos (el mínimo permitido):

```text
MichiPey__Qr__Lifetime=00:06:00 bash /vagrant/scripts/run-api.sh
MichiPey__Qr__Lifetime=00:06:00 bash /vagrant/scripts/run-worker.sh
```

Emitan un QR, no lo paguen y esperen unos 7 minutos. Al terminar, reinícienlos sin esa variable.

```bash
sql "SELECT status, issued_at, expires_at, burned_at, qr_string_encrypted IS NULL AS texto_borrado
  FROM michipey.codi_qr_attempt ORDER BY issued_at DESC LIMIT 5"
```

---

## F. Revisar por dentro

### Base de datos

```bash
sql "SELECT title, status, total_amount, created_at FROM michipey.bill ORDER BY created_at DESC LIMIT 5"
sql "SELECT action, entity_type, occurred_at FROM michipey.audit_log ORDER BY occurred_at DESC LIMIT 10"
```

Desde Windows (DBeaver, pgAdmin…): host `127.0.0.1`, puerto **45432**, base `michipey`, usuario `michipey_app` con
`DB_APP_PASSWORD`, o `michipey_owner` con `DB_OWNER_PASSWORD`. El correo, el texto del QR y el contenido de los webhooks
se ven cifrados; es intencional.

### RabbitMQ

<http://127.0.0.1:45673>, usuario `michipey_app` y `RABBITMQ_APP_PASSWORD`. En *Queues* deben existir
`michipey.webhooks` y `michipey.api.bill-changes`, sin mensajes acumulados. En `wolverine-dead-letter-queue` quedan los
mensajes que no se pudieron procesar (por ejemplo, los de la parte C).

### Postman, Insomnia o Bruno

Hay una colección lista con 60 peticiones y sus verificaciones: `tests/postman/MichiPey.postman_collection.json`.
Repite las partes B y C; la carpeta 6 emite un QR real con Pey; la carpeta 7 prueba el registro, los términos, la
edición del perfil (también `EMAIL_UNCHANGED`) y que un usuario no ve ni cancela las cuentas de otro; y la carpeta 8
prueba la pausa por contraseñas incorrectas en un teléfono mientras otro entra normal.

La colección no guarda variables. Todas viven en tres entornos, uno por archivo en la misma carpeta:

| Entorno | Archivo | `baseUrl` | `allowWrites` | `allowFakeWebhooks` |
|---|---|---|---|---|
| `MichiPey · develop` | `MichiPey.develop.postman_environment.json` | `http://127.0.0.1:48080` | `true` | `true` |
| `MichiPey · staging` | `MichiPey.staging.postman_environment.json` | vacía: llénenla cuando exista | `true` | `false` |
| `MichiPey · production` | `MichiPey.production.postman_environment.json` | vacía: llénenla cuando exista | `false` | `false` |

1. Importen la colección y los tres entornos (Postman: *Import*, pueden arrastrar los cuatro archivos juntos).
2. En *Environments*, abran `MichiPey · develop` y, en la columna **Current value**, llenen `staffEmail` y
   `staffPassword` (los `DEV_STAFF_*` de `michipey.env`) y `webhookSecret` (`PEY_WEBHOOK_SECRET`).
3. Selecciónenlo en el selector de entornos (arriba a la derecha).
4. Con la API encendida, ejecuten las carpetas 1 a 5 con el *Runner*. La carpeta 6 ejecútenla aparte.
5. Las carpetas 7 y 8 van aparte. Cada ejecución crea usuarios de prueba nuevos (`QA-<número>@example.com` y
   `lock-<número>@example.com`); el registro admite 5 por minuto por IP, así que no las ejecuten más de una vez por
   minuto. Al terminar, la sesión guardada en el entorno es la del usuario de prueba; vuelvan a ejecutar "Login" de la
   carpeta 1 para regresar a la suya.
6. La carpeta 1 acepta los términos de su usuario si faltaban ("Aceptar términos (si faltaban)"); en production se
   salta, así que ese usuario debe aceptarlos desde la app.
7. Cada entorno genera su propio `deviceId` la primera vez (el `X-Device-Id` del login), como haría la app.

Protecciones que trae la colección:

- **Sin entorno de MichiPey no sale ninguna petición.** Si no hay entorno seleccionado, o es el de otro proyecto,
  Postman muestra un error en lugar de enviarla. También falla si el entorno no tiene `baseUrl`.
- **`allowWrites`** permite crear y cancelar cuentas y emitir QR. **`allowFakeWebhooks`** permite mandar webhooks de
  prueba. Si no valen `"true"`, esas peticiones se saltan y la consola de Postman dice por qué.
- **En production** las dos valen `"false"`: solo corren lecturas, login, refresh y logout. El registro y los cambios
  de perfil también se saltan. No cambien eso.
- Cada entorno guarda su propia sesión (`accessToken`, `refreshToken`) y los `id` de sus cuentas, así que no se
  mezclan.

Las contraseñas, el secreto y los tokens están marcados como *secret* y vacíos en los archivos. Llénenlos solo en
**Current value**, que se queda en su computadora. No los pongan en *Initial value*, que se sincroniza con la nube de
Postman, ni exporten un entorno con valores.

### Problemas comunes

| Síntoma | Causa y solución |
|---|---|
| `Connection refused` en el 8080 (o en el 48080 desde Windows) | La API no está iniciada o sigue compilando: revisen la terminal 1 |
| `vagrant up` dice que un puerto está ocupado | Otro contenedor (`cocinapatito-dev`) u otro programa lo usa: `docker ps` y `Get-NetTCPConnection -LocalPort <puerto> -State Listen`. Si no pueden liberarlo, cámbienlo con su variable `MICHIPEY_HOST_*` (tabla D28 de docs/08) |
| 401 en todo | El token venció (15 min): `login` |
| 429 `LOGIN_TEMPORARILY_LOCKED` al iniciar sesión | 5 contraseñas incorrectas desde este teléfono: esperen los segundos de `Retry-After` (máximo 5 min) o usen otro `X-Device-Id` |
| 429 sin `code` | Límite por minuto (login 20, registro 5, refresh 60 por IP; perfil 10 por usuario): esperen 60 s |
| 403 `TERMS_ACCEPTANCE_REQUIRED` | El usuario no ha aceptado los términos: `api POST /api/auth/me/terms '{"accepted":true}'` (B1) |
| 400 al iniciar sesión con `X-Device-Name` | El encabezado tiene acentos o símbolos como `·`: solo ASCII |
| 404 `BANK_ACCOUNT_NOT_FOUND` al crear una cuenta | `PEY_BANK_ACCOUNT_ID` estaba vacío: llénenlo y ejecuten `bootstrap.sh` |
| 503 `PEY_NOT_CONFIGURED` | Falta `PEY_API_KEY`, o no reiniciaron la API después de ponerla |
| 502 `PEY_REJECTED` | Pey rechazó la petición; el código de Pey sale en la terminal de la API (key o `bankAccountId` incorrectos, CoDi inactivo) |
| El webhook de Pey da 401 | `PEY_WEBHOOK_SECRET` no es el de esa API key, o el reloj del contenedor está mal (`date -u`) |
| El pago llega pero no se marca | Vean la terminal del Worker y `last_error` en `michipey.webhook_event`; la conciliación vuelve a intentarlo cada 60 s |
| El webhook se queda en `RECEIVED` aunque ya hay API key | Quedó otro Worker encendido con la configuración vieja y tomó el mensaje: `pgrep -af MichiPey.Worker`, deténganlo y dejen solo uno |
| Empezar de cero con la base | Detengan el contenedor con `vagrant halt`, muevan `%LOCALAPPDATA%\MichiPey\postgres` a otro lugar, y ejecuten `vagrant up` y `bootstrap.sh` |

Pruebas automáticas (unitarias y de integración): `bash /vagrant/scripts/test.sh`.
