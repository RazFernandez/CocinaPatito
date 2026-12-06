# Guía para desarrolladores

Backend puro (.NET 10, Dapper, PostgreSQL 18) que divide una cuenta entre varias personas y
cobra a cada participante con un QR CoDi generado a través de la API de Pey.

## Documentación de diseño

| Documento | Contenido |
|---|---|
| [diseno-backend-2026-11-28.pdf](diseno-backend-2026-11-28.pdf) | **Documento de diseño vigente**: decisiones, arquitectura, flujos, base de datos, seguridad y glosario |
| [04-database-uml.md](04-database-uml.md) | Diagrama UML de la base de datos, versión final ([PNG](database-uml.png)) |
| [06-architecture-diagram.md](06-architecture-diagram.md) | Vista general, capas hexagonales y entorno de desarrollo ([PNG](architecture.png), [capas](architecture-layers.png), [entorno](architecture-dev-env.png)) |
| [07-flow-diagrams.md](07-flow-diagrams.md) | Flujos: crear cuenta, emitir QR, cobro, vencimiento y estados |
| [08-entorno-local-y-webhooks.md](08-entorno-local-y-webhooks.md) | Entorno local (Vagrant + Docker), puertos, datos y evaluación de webhooks (D27–D32) |
| [09-guia-pruebas-manuales.md](09-guia-pruebas-manuales.md) | **Cómo probar el backend a mano en local**, paso a paso y con los resultados esperados ([PDF](guia-pruebas-manuales-2026-11-29.pdf)) |
| [10-despliegue-railway.md](10-despliegue-railway.md) | **Cómo publicar el backend en Railway** (Postgres, RabbitMQ, API, Worker y webhook de Pey), paso a paso ([PDF](despliegue-railway-2026-12-06.pdf)) |
| [11-consumo-api-frontend.md](11-consumo-api-frontend.md) | **Cómo consume la API la app**: URLs, sesión, endpoints, errores y avisos en vivo (SSE) ([PDF](consumo-api-frontend-2026-12-06.pdf)) |

Los documentos anteriores (01, 02, 03 y 05) se retiraron en la reorganización del repositorio y siguen
disponibles en el historial de git.

## Arranque, estructura y API

Ver [../README.md](../README.md).

## Reglas del proyecto

- Identificadores, comentarios y documentación XML en inglés.
- Prohibido el SQL dinámico: solo sentencias estáticas parametrizadas (Dapper).
- Dinero siempre en `decimal` / `numeric(14,2)` con `currency_code`.
- Ningún secreto en el repositorio: `provision/michipey.env` y `provision/michipey.keys.env` están ignorados por git.
- Nada que guarde datos o maneje sesiones se registra como Singleton.
- Cada miembro público lleva `<summary>`; los centrales incluyen `<example>`.
