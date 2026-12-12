-- =============================================================================
-- MichiPey — 0003 (10-dec-2026): sessions per phone, failed logins and terms as a flag.
--
-- 1. staff_session: one row per phone where a user logged in. The phone is identified by an
--    installation id that the app generates at random (never a MAC address or IMEI); only its HMAC
--    is stored. Refresh tokens belong to a session, so a phone can be signed out alone.
-- 2. login_failure: wrong passwords per e-mail and phone. Five in 15 minutes lock that phone for
--    that e-mail for 5 minutes; twenty from any phone pause new logins of that e-mail for 5 minutes.
--    Open sessions are never closed by failed logins.
-- 3. Terms and privacy notice as a flag on staff_user (terms_accepted + terms_accepted_at). The
--    notice version is no longer stored; privacy_consent keeps the history of acceptances.
-- =============================================================================

-- -------------------------------------------------------------------- terms ----
ALTER TABLE michipey.staff_user
    ADD COLUMN terms_accepted    boolean     NOT NULL DEFAULT false,
    ADD COLUMN terms_accepted_at timestamptz,
    ADD CONSTRAINT ck_staff_user_terms_accepted CHECK (terms_accepted = (terms_accepted_at IS NOT NULL));

-- Users who already accepted keep their first acceptance.
UPDATE michipey.staff_user AS u
SET terms_accepted = true, terms_accepted_at = c.first_accepted_at
FROM (SELECT staff_user_id, min(accepted_at) AS first_accepted_at FROM michipey.privacy_consent GROUP BY staff_user_id) AS c
WHERE c.staff_user_id = u.id;

ALTER TABLE michipey.privacy_consent DROP COLUMN notice_version;

-- ---------------------------------------------------------------- sessions ----
CREATE TABLE michipey.staff_session (
    id               uuid        PRIMARY KEY DEFAULT uuidv7(),
    staff_user_id    uuid        NOT NULL REFERENCES michipey.staff_user (id),
    device_key_hash  bytea       NOT NULL,
    device_label     text        CHECK (device_label IS NULL OR char_length(device_label) BETWEEN 1 AND 100),
    created_at       timestamptz NOT NULL,
    last_seen_at     timestamptz NOT NULL,
    revoked_at       timestamptz
);
CREATE INDEX ix_staff_session_user_active ON michipey.staff_session (staff_user_id, device_key_hash) WHERE revoked_at IS NULL;

-- Tokens issued before this migration have no session; they keep working until they expire.
ALTER TABLE michipey.refresh_token ADD COLUMN session_id uuid REFERENCES michipey.staff_session (id);
CREATE INDEX ix_refresh_token_session_active ON michipey.refresh_token (session_id) WHERE revoked_at IS NULL;

-- ----------------------------------------------------------- failed logins ----
CREATE TABLE michipey.login_failure (
    id               uuid        PRIMARY KEY DEFAULT uuidv7(),
    email_hash       bytea       NOT NULL,
    device_key_hash  bytea       NOT NULL,
    failed_at        timestamptz NOT NULL
);
CREATE INDEX ix_login_failure_email ON michipey.login_failure (email_hash, failed_at);
CREATE INDEX ix_login_failure_failed_at ON michipey.login_failure (failed_at);

-- --------------------------------------------------------------- privileges ----
GRANT SELECT, INSERT, UPDATE ON michipey.staff_session TO michipey_app;
-- Failed logins are deleted after a successful login and once they are a day old.
GRANT SELECT, INSERT, DELETE ON michipey.login_failure TO michipey_app;
