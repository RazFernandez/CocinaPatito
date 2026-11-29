-- =============================================================================
-- MichiPey — 0002: least-privilege grants for the application role michipey_app (OWASP A01).
-- The role itself (LOGIN, password) is created by provision/bootstrap.sh before migrations run.
--
-- The API and the Worker connect as michipey_app: they can read and write rows, but cannot create,
-- alter or drop objects, and cannot change or delete payments or audit entries.
-- =============================================================================

GRANT USAGE ON SCHEMA michipey TO michipey_app;

GRANT SELECT ON michipey.currency, michipey.business_bank_account TO michipey_app;

GRANT SELECT, INSERT, UPDATE ON
    michipey.staff_user,
    michipey.refresh_token,
    michipey.bill,
    michipey.bill_participant,
    michipey.codi_qr_attempt,
    michipey.webhook_event,
    michipey.data_subject_request
TO michipey_app;

-- Append-only tables.
GRANT SELECT, INSERT ON michipey.payment, michipey.audit_log, michipey.privacy_consent TO michipey_app;

GRANT USAGE ON SEQUENCE michipey.pey_num_ref_seq TO michipey_app;

-- Wolverine message storage (transactional outbox and inbox), one schema per service. Its tables
-- are created by `MichiPey.Tools migrate` with the owner role; the default privileges below give
-- the application role row access to them.
CREATE SCHEMA IF NOT EXISTS wolverine_api;
CREATE SCHEMA IF NOT EXISTS wolverine_worker;
GRANT USAGE ON SCHEMA wolverine_api, wolverine_worker TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_api    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_worker GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_api    GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_worker GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_api    GRANT EXECUTE ON FUNCTIONS TO michipey_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA wolverine_worker GRANT EXECUTE ON FUNCTIONS TO michipey_app;
