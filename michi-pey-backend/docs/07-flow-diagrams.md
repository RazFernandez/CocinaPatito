# Diagramas de flujo (versión final de diseño)

Cómo se comporta el sistema en cada operación importante. La explicación detallada de cada paso
está en el documento PDF de diseño de esta carpeta.

Renderizados: [flow-create-bill.png](flow-create-bill.png) · [flow-issue-qr.png](flow-issue-qr.png) ·
[flow-payment.png](flow-payment.png) · [flow-expiry.png](flow-expiry.png) · [states.png](states.png)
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
    participant A as SplitBill.Api
    participant D as PostgreSQL
    participant Q as RabbitMQ
    participant W as SplitBill.Worker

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

## 4. Vencimiento y conciliación

```mermaid
flowchart TD
    classDef start fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef step fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.2px
    classDef check fill:#FEF3C7,stroke:#B45309,color:#1F1300,stroke-width:1.2px
    classDef done fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef pey fill:#F3E8FF,stroke:#7E22CE,color:#2E1065,stroke-width:1.2px

    A(["Cada 60 s el Worker toma<br/>los intentos ACTIVOS"]):::start
    B["Preguntar a Pey por cada QR"]:::pey
    C{"¿Pey lo reporta pagado?"}:::check
    D["Registrar el pago con origen<br/>CONCILIACIÓN, igual que un webhook"]:::step
    E{"¿Ya pasaron 20 min?"}:::check
    F(["Sigue ACTIVO"]):::done
    G["Marcar VENCIDO y<br/>borrar el texto escaneable"]:::step
    H["Evento CodiQrExpired"]:::step
    I(["SSE vencido<br/>Flutter ofrece un QR nuevo"]):::done
    J(["SSE pagado"]):::done

    A --> B --> C
    C -- "Sí" --> D --> J
    C -- "No" --> E
    E -- "No" --> F
    E -- "Sí" --> G --> H --> I
```

## 5. Estados de la cuenta, de la persona y del intento de QR

```mermaid
stateDiagram-v2
    direction LR
    state "Cuenta" as Bill {
        [*] --> ABIERTA
        ABIERTA --> LIQUIDADA : paga la última persona
        ABIERTA --> CANCELADA : el personal la cancela
        LIQUIDADA --> [*]
        CANCELADA --> [*]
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
        ACTIVO --> CANCELADO : se cancela la cuenta
        VENCIDO --> PAGADO : pago tardío confirmado
        REEMPLAZADO --> PAGADO : pago tardío confirmado
        PAGADO --> [*]
    }
```
