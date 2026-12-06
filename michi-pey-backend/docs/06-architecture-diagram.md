# Diagramas de arquitectura (versión final de diseño)

Reflejan todas las decisiones cerradas al 28 de noviembre de 2026: app interna de **un solo
negocio**, Flutter como cliente del personal, Wolverine con RabbitMQ, **SSE oficial** para tiempo
real, **historial de intentos de QR**, y entorno local en **un solo contenedor** de Vagrant con
.NET 10, PostgreSQL 18, RabbitMQ y el agente de **ngrok**.

La explicación completa está en el documento PDF de diseño de esta carpeta.

Renderizados: [architecture.png](architecture.png) · [architecture-layers.png](architecture-layers.png) ·
[architecture-dev-env.png](architecture-dev-env.png) (y sus `.svg`).

## 1. Vista general: quién habla con quién

```mermaid
flowchart TB
    classDef person fill:#FDE68A,stroke:#B45309,color:#1F1300,stroke-width:1.5px
    classDef client fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F,stroke-width:1.5px
    classDef backend fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.5px
    classDef data fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef external fill:#F3E8FF,stroke:#7E22CE,color:#2E1065,stroke-width:1.5px
    classDef edge fill:#FFF7ED,stroke:#C2410C,color:#431407,stroke-width:1.5px,stroke-dasharray:6 4

    subgraph NEGOCIO["🏪 Negocio"]
        direction TB
        STAFF(["Personal que cobra"]):::person
        FLUTTER["App Flutter<br/>crea la cuenta · muestra el QR<br/>ve quién pagó y cuánto falta"]:::client
        STAFF --> FLUTTER
    end

    subgraph CLIENTE["🙋 Cliente que paga"]
        BANK(["App de su banco<br/>sin cuenta en nuestro sistema"]):::person
    end

    subgraph INTERNET["🌐 Internet"]
        direction TB
        PEY[["Pey · API CoDi"]]:::external
        BANXICO[["Banxico · CoDi"]]:::external
        NGROKEDGE["ngrok<br/>dominio fijo HTTPS"]:::edge
    end

    subgraph LOCAL["💻 Contenedor Vagrant"]
        direction TB
        NGROK["Agente ngrok"]:::edge
        subgraph BACKEND["Backend .NET 10"]
            direction TB
            API["MichiPey.Api<br/>REST + JWT · SSE · webhook"]:::backend
            WORKER["MichiPey.Worker<br/>registra pagos · vence QR<br/>concilia con Pey"]:::backend
        end
        RABBIT[("RabbitMQ<br/>eventos con Wolverine")]:::data
        POSTGRES[("PostgreSQL 18<br/>datos · inbox · outbox")]:::data
    end

    FLUTTER -- "HTTPS + JWT" --> API
    API -- "SSE: pagado · vencido" --> FLUTTER
    FLUTTER -. "muestra el QR" .-> BANK
    BANK -- "transfiere por CoDi" --> BANXICO
    BANXICO <--> PEY
    API -- "1 · pide el QR con la API key" --> PEY
    PEY -- "2 · webhook firmado" --> NGROKEDGE
    NGROKEDGE --> NGROK
    NGROK --> API
    API -- "Dapper · SQL estático" --> POSTGRES
    API -- "outbox" --> RABBIT
    RABBIT --> WORKER
    WORKER --> POSTGRES
    WORKER -- "3 · verifica el pago" --> PEY
```

## 2. Capas del backend: arquitectura hexagonal

```mermaid
block-beta
    columns 4
    inTitle["ADAPTADORES DE ENTRADA"]:4
    i1["Endpoints REST<br/>JWT · serializers"] i2["Webhook de Pey<br/>firma · inbox"] i3["Handlers de Wolverine<br/>eventos de RabbitMQ"] i4["Jobs<br/>vencimiento · conciliación"]
    down1<["invocan"]>(down):4
    appTitle["APPLICATION · casos de uso y puertos"]:4
    a1["Crear cuenta"] a2["Emitir QR"] a3["Registrar pago<br/>vencer QR"] a4["Resumen · canal SSE<br/>login · logout"]
    down2<["aplican las reglas de"]>(down):4
    domTitle["DOMAIN · reglas puras, sin dependencias"]:4
    d1["Cuenta y participantes<br/>1 a 20 · etiqueta opcional"] d2["Reparto de a un centavo<br/>mínimos por persona"] d3["Intentos de QR<br/>20 min · 15 s"] d4["Eventos de dominio"]
    up1<["implementan los puertos de Application"]>(up):4
    outTitle["ADAPTADORES DE SALIDA"]:4
    o1["Repositorios Dapper<br/>PostgreSQL"] o2["Cliente de Pey<br/>reintentos controlados"] o3["Outbox Wolverine<br/>RabbitMQ"] o4["Cifrado AES-GCM<br/>tokens JWT"]
    classDef title fill:#F5F5F4,stroke:#A8A29E,color:#1C1917
    classDef inbound fill:#DBEAFE,stroke:#1D4ED8,color:#0B1B3F
    classDef app fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B
    classDef domain fill:#FEF3C7,stroke:#B45309,color:#1F1300
    classDef outbound fill:#DCFCE7,stroke:#15803D,color:#052E16
    classDef arrow fill:#E2E8F0,stroke:#64748B,color:#0F172A
    class inTitle,appTitle,domTitle,outTitle title
    class i1,i2,i3,i4 inbound
    class a1,a2,a3,a4 app
    class d1,d2,d3,d4 domain
    class o1,o2,o3,o4 outbound
    class down1,down2,up1 arrow
```

## 3. Entorno de desarrollo: un solo contenedor

```mermaid
flowchart LR
    classDef host fill:#F1F5F9,stroke:#64748B,color:#0F172A,stroke-width:1.2px
    classDef svc fill:#E0E7FF,stroke:#4338CA,color:#1E1B4B,stroke-width:1.5px
    classDef data fill:#DCFCE7,stroke:#15803D,color:#052E16,stroke-width:1.5px
    classDef edge fill:#FFF7ED,stroke:#C2410C,color:#431407,stroke-width:1.5px,stroke-dasharray:6 4
    classDef external fill:#F3E8FF,stroke:#7E22CE,color:#2E1065,stroke-width:1.5px

    subgraph WINDOWS["🪟 Windows de cada dev"]
        direction TB
        VAGRANT["Vagrant<br/>vagrant up · ssh · halt"]:::host
        DOCKER["Docker Desktop"]:::host
        TOOLS["DBeaver · pgAdmin<br/>127.0.0.1:45432"]:::host
        BROWSER["Navegador<br/>consola RabbitMQ :45673"]:::host
        EMU["Emulador Android<br/>10.0.2.2:48080"]:::host
        subgraph CT["📦 Contenedor de desarrollo"]
            direction TB
            API["MichiPey.Api :8080"]:::svc
            WORKER["MichiPey.Worker"]:::svc
            PG[("PostgreSQL 18 :5432")]:::data
            MQ[("RabbitMQ :5672")]:::data
            NG["Agente ngrok"]:::edge
            SRC["/vagrant<br/>código compartido con Windows"]:::host
        end
        VAGRANT --> DOCKER
        DOCKER --> CT
    end

    NGE["ngrok en internet<br/>dominio fijo de cada dev"]:::edge
    PEY[["Pey"]]:::external
    PHONE(["Teléfono físico<br/>con Flutter"]):::host

    PEY -- "webhook" --> NGE
    PHONE -- "HTTPS" --> NGE
    NGE --> NG
    NG --> API
    TOOLS -. "45432 → 5432" .-> PG
    BROWSER -. "45673 → 15672" .-> MQ
    EMU -. "48080 → 8080" .-> API
    API --> PG
    API --> MQ
    MQ --> WORKER
    WORKER --> PG
```
