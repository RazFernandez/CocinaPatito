# Diagramas de flujo (versión final de diseño)

Cómo se comporta el sistema en cada operación importante. La explicación detallada de cada paso
está en el documento PDF de diseño de esta carpeta.

Renderizados: [flow-create-bill.png](flow-create-bill.png) · [flow-issue-qr.png](flow-issue-qr.png) ·
[flow-payment.png](flow-payment.png) · [qr-timeline.png](qr-timeline.png) · [flow-expiry.png](flow-expiry.png) ·
[states.png](states.png)
(y sus `.svg`).

## 1. Crear la cuenta y repartir

```mermaid
flowchart TD
    classDef start fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef step fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.2px
    classDef check fill:#FEF3C7,stroke:#B45309,color:#1F1300,stroke-width:1.2px
    classDef reject fill:#FEE2E2,stroke:#DC2626,color:#450A0A,stroke-width:1.2px
    classDef done fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px

    A(["El personal captura total, personas,<br/>método y etiquetas opcionales"]):::start
    B{"¿Entre 1 y 20 personas?"}:::check
    C{"¿Método?"}:::check
    D["Base = total ÷ personas,<br/>redondeado a 2 decimales"]:::step
    E["Diferencia = total − base × personas"]:::step
    F["Repartir la diferencia de a 1 centavo<br/>empezando por la posición 1"]:::step
    G{"¿Los montos suman<br/>exactamente el total?"}:::check
    H{"¿Cada parte cumple el mínimo?<br/>1 persona: 0.01 · 2 a 5: 10 · 6 a 20: 20"}:::check
    I["Etiquetas vacías se llenan<br/>como Persona 1, Persona 2…"]:::step
    J[("Una transacción:<br/>cuenta + participantes + evento")]:::step
    K(["201 · cuenta ABIERTA<br/>con la parte de cada persona"]):::done
    X1["400 · máximo 20 personas"]:::reject
    X2["400 · los montos no cuadran"]:::reject
    X3["400 · una parte queda<br/>debajo del mínimo"]:::reject

    A --> B
    B -- "No" --> X1
    B -- "Sí" --> C
    C -- "Partes iguales" --> D --> E --> F --> H
    C -- "Montos propios" --> G
    G -- "No" --> X2
    G -- "Sí" --> H
    H -- "No" --> X3
    H -- "Sí" --> I --> J --> K
```

## 2. Emitir el QR de una persona

```mermaid
flowchart TD
    classDef start fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef step fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.2px
    classDef check fill:#FEF3C7,stroke:#B45309,color:#1F1300,stroke-width:1.2px
    classDef reject fill:#FEE2E2,stroke:#DC2626,color:#450A0A,stroke-width:1.2px
    classDef done fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef pey fill:#F3E8FF,stroke:#7E22CE,color:#2E1065,stroke-width:1.2px

    A(["El personal toca Generar QR<br/>para una persona"]):::start
    B{"¿Cuenta ABIERTA y<br/>persona PENDIENTE?"}:::check
    C{"¿Pasaron 15 s desde<br/>su último intento?"}:::check
    D{"¿Tiene un intento ACTIVO?"}:::check
    E["Preguntar a Pey si ese QR<br/>ya se pagó"]:::pey
    F{"¿Pey lo reporta pagado?"}:::check
    G["Registrar el pago<br/>y no emitir otro QR"]:::step
    H["Marcar el intento REEMPLAZADO<br/>y borrar su texto escaneable"]:::step
    I["Pedir QR a Pey: monto exacto · 1200 s<br/>cuenta del negocio · referencias"]:::pey
    J{"¿Pey respondió bien?"}:::check
    K[("Guardar intento ACTIVO:<br/>IDC · texto cifrado · vence en 20 min")]:::step
    L(["201 · texto del QR y hora de vencimiento<br/>Flutter lo dibuja"]):::done
    Z(["200 · la persona ya había pagado"]):::done
    X1["409 · no se puede cobrar"]:::reject
    X2["429 · segundos restantes"]:::reject
    X3["503 · reintentar después<br/>sin reintento automático"]:::reject

    A --> B
    B -- "No" --> X1
    B -- "Sí" --> C
    C -- "No" --> X2
    C -- "Sí" --> D
    D -- "Sí" --> E --> F
    F -- "Sí" --> G --> Z
    F -- "No" --> H --> I
    D -- "No" --> I
    I --> J
    J -- "No" --> X3
    J -- "Sí" --> K --> L
```

## 3. Cobro y aviso de pago

```mermaid
sequenceDiagram
    autonumber
    participant F as App Flutter
    participant C as App del banco
    participant B as Banxico CoDi
    participant P as Pey
    participant N as ngrok
    participant A as MichiPey.Api
    participant D as PostgreSQL
    participant Q as RabbitMQ
    participant W as MichiPey.Worker

    F->>C: Muestra el QR en pantalla
    C->>B: El cliente escanea y autoriza
    B->>P: Confirma la transferencia
    P->>N: Webhook firmado codi.qr.payment_received
    N->>A: Reenvía a /webhooks/pey
    A->>A: Verifica firma y hora, máximo 5 min de diferencia
    A->>D: Guarda el aviso en el inbox si es nuevo
    A-->>P: 200 en menos de 1 segundo
    A->>Q: Publica el evento por el outbox
    Q->>W: Entrega el evento
    W->>P: Consulta las transacciones de ese QR
    P-->>W: PAID y monto
    W->>D: Una transacción con pago, persona, intento, cuenta y evento
    W->>Q: Publica ParticipantPaid
    Q->>A: Entrega el evento
    A-->>F: SSE pagado con el faltante actualizado
    F->>F: Quita el QR de la pantalla
```

## 4. Línea de tiempo del QR

Una sola vida para Pey y para el backend, y una ventana posterior igual a la tolerancia de los
webhooks. Los dos tiempos salen de la configuración: vida del QR 20 min y tolerancia de webhooks 5 min.

```mermaid
flowchart LR
    classDef t0 fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef live fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef edge fill:#FEF3C7,stroke:#B45309,color:#1F1300,stroke-width:1.5px
    classDef grace fill:#FFF7ED,stroke:#C2410C,color:#431407,stroke-width:1.5px,stroke-dasharray:6 4
    classDef closed fill:#F1F5F9,stroke:#64748B,color:#0F172A,stroke-width:1.5px

    T0(["Minuto 0<br/>el backend pide el QR a Pey<br/>con expiration = 1200 s"]):::t0
    LIVE["Minutos 0 a 20<br/>QR visible y pagable<br/>webhook al instante<br/>conciliación cada 60 s"]:::live
    T20(["Minuto 20<br/>Pey y el backend lo vencen<br/>Flutter lo oculta<br/>se borra el texto"]):::edge
    GRACE["Minutos 20 a 25<br/>ventana de avisos tardíos<br/>igual a la tolerancia<br/>de los webhooks"]:::grace
    T25(["Minuto 25<br/>última consulta a Pey<br/>se deja de revisar"]):::closed

    T0 --> LIVE --> T20 --> GRACE --> T25
```

## 5. Vencimiento y conciliación

```mermaid
flowchart TD
    classDef start fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef step fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.2px
    classDef check fill:#FEF3C7,stroke:#B45309,color:#1F1300,stroke-width:1.2px
    classDef done fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef pey fill:#F3E8FF,stroke:#7E22CE,color:#2E1065,stroke-width:1.2px
    classDef closed fill:#F1F5F9,stroke:#64748B,color:#0F172A,stroke-width:1.2px

    A(["Cada 60 s el Worker toma los intentos ACTIVOS<br/>y los VENCIDOS, REEMPLAZADOS o CANCELADOS<br/>hasta 5 min después de su vencimiento"]):::start
    B["Preguntar a Pey por cada QR<br/>y anotar la hora de la revisión"]:::pey
    C{"¿Pey lo reporta pagado?"}:::check
    D["Registrar el pago con origen<br/>CONCILIACIÓN, igual que un webhook"]:::step
    J(["SSE pagado"]):::done
    E{"¿El intento sigue ACTIVO?"}:::check
    F{"¿Llegó al minuto 20?"}:::check
    G(["Sigue ACTIVO"]):::done
    H["Marcar VENCIDO y<br/>borrar el texto escaneable"]:::step
    I(["SSE vencido<br/>Flutter ofrece un QR nuevo"]):::done
    K{"¿Pasaron 5 min<br/>desde que venció?"}:::check
    L(["Se revisa otra vez en 60 s"]):::done
    M(["Cierre: deja de consultarse<br/>un aviso tardío se sigue aceptando"]):::closed

    A --> B --> C
    C -- "Sí" --> D --> J
    C -- "No" --> E
    E -- "Sí" --> F
    F -- "No" --> G
    F -- "Sí" --> H --> I
    E -- "No, ya terminó" --> K
    K -- "No" --> L
    K -- "Sí" --> M
```

## 6. Estados de la cuenta, de la persona y del intento de QR

```mermaid
stateDiagram-v2
    direction LR
    state "Cuenta" as Bill {
        [*] --> ABIERTA
        ABIERTA --> LIQUIDADA : paga la última persona
        ABIERTA --> CANCELADA : el personal la cancela, sin pagos
        ABIERTA --> CERRADA : el personal la cierra, con pendientes
        LIQUIDADA --> [*]
        CANCELADA --> [*]
        CERRADA --> [*]
    }
    state "Persona" as Participant {
        [*] --> PENDIENTE
        PENDIENTE --> PAGADA : Pey confirma su pago
        PAGADA --> [*]
    }
    state "Intento de QR" as Attempt {
        [*] --> ACTIVO
        ACTIVO --> PAGADO : Pey confirma el pago
        ACTIVO --> VENCIDO : pasan 20 min
        ACTIVO --> REEMPLAZADO : se pide uno nuevo
        ACTIVO --> CANCELADO : se cancela o cierra la cuenta
        VENCIDO --> PAGADO : aviso tardío confirmado
        REEMPLAZADO --> PAGADO : aviso tardío confirmado
        PAGADO --> [*]
    }
```
