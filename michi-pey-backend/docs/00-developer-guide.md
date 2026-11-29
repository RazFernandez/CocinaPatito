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

Los documentos anteriores (01, 02, 03 y 05) se retiraron en la reorganización del repositorio y siguen
disponibles en el historial de git. Las secciones de abajo describen la estructura prevista para la solución
MichiPey; las rutas exactas se confirmarán al implementarla dentro de `michi-pey-backend`.

## Estructura

```
SQL/                         Scripts DDL versionados (0001_initial_schema.sql, 0002_app_role.sql)
src/MichiPey.Domain/         Dominio puro: Money, SplitCalculator, Bill, CodiQr, eventos
tests/MichiPey.Domain.Tests  Pruebas xunit.v3 + Shouldly (TDD)
tools/codi-qr/               Extra: script Python que dibuja el QR a partir de una respuesta de Pey
Vagrantfile, provision/      Entorno de desarrollo: Vagrant con Docker, .NET 10 y PostgreSQL 18
Directory.Build.props        Reglas de compilación compartidas (nullable, warnings as errors, XML docs)
Directory.Packages.props     Versiones de paquetes centralizadas y fijas
```

Capas pendientes (siguiente bloque): `MichiPey.Application`, `MichiPey.Infrastructure`,
`MichiPey.Api`, `MichiPey.Worker`, Dockerfile y docker-compose.

## Requisitos

- Docker Desktop y Vagrant 2.4+: el entorno completo se levanta con `vagrant up --provider=docker`.
  Usuario y contraseñas de la base se configuran en `provision/db.env`.
  Ver [provision/README.md](../provision/README.md).
- Opcional en Windows: .NET SDK 10.0.x para compilar fuera del contenedor.

## Pruebas

```bash
dotnet test
```

## Base de datos

Aplicar el esquema a una instancia local de PostgreSQL 18:

```bash
docker run -d --name michipey-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=michipey -p 5432:5432 postgres:18
```

```bash
docker exec -i michipey-pg psql -U postgres -d michipey -v ON_ERROR_STOP=1 < SQL/0001_initial_schema.sql
```

```bash
docker exec -i michipey-pg psql -U postgres -d michipey -v ON_ERROR_STOP=1 < SQL/0002_app_role.sql
```

La contraseña del rol `michipey_app` se asigna fuera del repositorio (`ALTER ROLE … PASSWORD`).

## Reglas del proyecto

- Identificadores, comentarios y documentación XML en inglés.
- Prohibido el SQL dinámico: solo sentencias estáticas parametrizadas.
- Dinero siempre en `decimal` / `numeric(14,2)` con `currency_code`.
- Ningún secreto en el repositorio: variables de entorno o gestor de secretos.
- Cada método público lleva `<summary>`; los centrales incluyen `<example>`.
