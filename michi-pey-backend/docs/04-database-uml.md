# Diagrama UML de la base de datos (versión final de diseño)

Diagrama de clases UML del esquema `michipey` en PostgreSQL 18, actualizado con todas las
decisiones al 28 de noviembre de 2026, con la migración `0003` del 10 de diciembre de 2026 (sesiones por teléfono,
intentos de login fallidos y términos como bandera) y con la `0004` del 11 de diciembre de 2026 (cuenta `CLOSED` con
`closed_at` y motivo de pago `BILL_CLOSED`). Cada clase es una tabla; los atributos llevan su tipo y las
marcas `«PK»` (llave primaria), `«FK»` (llave foránea) y `«UK»` (valor único).
La explicación tabla por tabla está en el documento PDF de diseño de esta carpeta.

Renderizado: [database-uml.png](database-uml.png) · [database-uml.svg](database-uml.svg)

> Nota Mermaid: `char3`, `char4`, `char7` y `numeric14_2` representan `char(3)`, `char(4)`,
> `char(7)` y `numeric(14,2)`; Mermaid interpreta los paréntesis como métodos.

```mermaid
classDiagram
    direction TB

    class currency {
        <<catalog>>
        code : char3 «PK»
        name : text
        minor_unit : smallint
        is_active : boolean
    }

    class staff_user {
        id : uuid «PK»
        email_encrypted : bytea
        email_hash : bytea «UK»
        display_name : text
        password_hash : text
        encryption_key_version : smallint
        status : text
        terms_accepted : boolean
        terms_accepted_at : timestamptz
        created_at : timestamptz
        updated_at : timestamptz
        deleted_at : timestamptz
    }

    class privacy_consent {
        id : uuid «PK»
        staff_user_id : uuid «FK»
        accepted_at : timestamptz
        ip_hash : bytea
    }

    class staff_session {
        id : uuid «PK»
        staff_user_id : uuid «FK»
        device_key_hash : bytea
        device_label : text
        created_at : timestamptz
        last_seen_at : timestamptz
        revoked_at : timestamptz
    }

    class refresh_token {
        id : uuid «PK»
        staff_user_id : uuid «FK»
        session_id : uuid «FK»
        token_hash : bytea «UK»
        issued_at : timestamptz
        expires_at : timestamptz
        revoked_at : timestamptz
        replaced_by_id : uuid «FK self»
    }

    class login_failure {
        id : uuid «PK»
        email_hash : bytea
        device_key_hash : bytea
        failed_at : timestamptz
    }

    class data_subject_request {
        id : uuid «PK»
        staff_user_id : uuid «FK»
        request_type : text
        status : text
        requested_at : timestamptz
        due_at : timestamptz
        resolved_at : timestamptz
        resolution_notes : text
    }

    class business_bank_account {
        id : uuid «PK»
        pey_bank_account_id : text «UK»
        alias : text
        clabe_last4 : char4
        codi_status : text
        is_default : boolean
        created_at : timestamptz
        updated_at : timestamptz
    }

    class bill {
        id : uuid «PK»
        created_by_user_id : uuid «FK»
        receiving_bank_account_id : uuid «FK»
        currency_code : char3 «FK»
        title : text
        total_amount : numeric14_2
        split_method : text
        status : text
        created_at : timestamptz
        updated_at : timestamptz
        settled_at : timestamptz
        cancelled_at : timestamptz
        closed_at : timestamptz
    }

    class bill_participant {
        id : uuid «PK»
        bill_id : uuid «FK»
        position : smallint
        label : text
        share_amount : numeric14_2
        status : text
        paid_at : timestamptz
        created_at : timestamptz
        updated_at : timestamptz
    }

    class codi_qr_attempt {
        <<history>>
        id : uuid «PK»
        participant_id : uuid «FK»
        pey_codi_qr_id : text «UK»
        qr_string_encrypted : bytea
        encryption_key_version : smallint
        amount_requested : numeric14_2
        pey_num_ref : char7
        status : text
        issued_at : timestamptz
        expires_at : timestamptz
        burned_at : timestamptz
        last_checked_at : timestamptz
    }

    class payment {
        <<immutable>>
        id : uuid «PK»
        codi_qr_attempt_id : uuid «FK»
        webhook_event_id : uuid «FK»
        source : text
        pey_transaction_id : text «UK»
        currency_code : char3 «FK»
        amount : numeric14_2
        paid_at : timestamptz
        pey_tracking_key : text
        payer_bank_code : integer
        is_unexpected : boolean
        unexpected_reason : text
        created_at : timestamptz
    }

    class webhook_event {
        <<inbox>>
        id : uuid «PK»
        provider_message_id : text «UK»
        event_type : text
        payload_encrypted : bytea
        encryption_key_version : smallint
        provider_timestamp : timestamptz
        received_at : timestamptz
        status : text
        attempts : smallint
        processed_at : timestamptz
        last_error : text
    }

    class audit_log {
        <<append-only>>
        id : uuid «PK»
        actor_user_id : uuid «FK»
        action : text
        entity_type : text
        entity_id : uuid
        ip_hash : bytea
        details : jsonb
        occurred_at : timestamptz
    }

    currency "1" <-- "0..*" bill : currency_code
    currency "1" <-- "0..*" payment : currency_code

    staff_user "1" <-- "0..*" bill : created_by_user_id
    staff_user "1" o-- "0..*" refresh_token : staff_user_id
    staff_user "1" o-- "0..*" staff_session : staff_user_id
    staff_session "0..1" o-- "0..*" refresh_token : session_id
    staff_user "1" o-- "0..*" privacy_consent : staff_user_id
    staff_user "1" o-- "0..*" data_subject_request : staff_user_id
    staff_user "0..1" <-- "0..*" audit_log : actor_user_id
    refresh_token "0..1" <-- "0..1" refresh_token : replaced_by_id

    business_bank_account "1" <-- "0..*" bill : receiving_bank_account_id

    bill "1" *-- "1..20" bill_participant : bill_id
    bill_participant "1" *-- "0..*" codi_qr_attempt : participant_id
    codi_qr_attempt "0..1" <-- "0..*" payment : codi_qr_attempt_id
    webhook_event "0..1" <-- "0..*" payment : webhook_event_id

    note for bill "OPEN · SETTLED · CLOSED (con pendientes) · CANCELLED (sin pagos)"
    note for bill_participant "Etiqueta opcional: vacía se guarda como Persona N"
    note for codi_qr_attempt "Un solo ACTIVO por persona · texto borrado al quemarse"
    note for payment "UNIQUE(pey_transaction_id) evita doble registro"
    note for staff_session "Una sesión por teléfono · id = claim sid del JWT"
    note for login_failure "Sin FK: también cuenta correos que no existen · se borra a las 24 h"
```
