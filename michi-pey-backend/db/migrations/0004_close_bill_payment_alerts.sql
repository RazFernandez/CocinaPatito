-- =============================================================================
-- MichiPey — 0004: close a partially paid bill and list the payments that need review (11-dec-2026).
--
-- CLOSED: the staff ends a bill with at least one payment and somebody still pending (they paid in cash
-- or left). Payments already received stay as they are. A bill without payments is cancelled instead.
-- =============================================================================

ALTER TABLE michipey.bill
    DROP CONSTRAINT bill_status_check,
    ADD COLUMN closed_at timestamptz,
    ADD CONSTRAINT bill_status_check CHECK (status IN ('OPEN', 'SETTLED', 'CANCELLED', 'CLOSED')),
    ADD CONSTRAINT ck_bill_closed_at CHECK ((status = 'CLOSED') = (closed_at IS NOT NULL));

-- BILL_CLOSED: money that arrived after the staff closed the bill.
ALTER TABLE michipey.payment
    DROP CONSTRAINT payment_unexpected_reason_check,
    ADD CONSTRAINT payment_unexpected_reason_check
        CHECK (unexpected_reason IN ('UNKNOWN_QR', 'AMOUNT_MISMATCH', 'OVERPAID', 'ALREADY_PAID', 'BILL_CANCELLED', 'BILL_CLOSED'));

-- GET /api/payments/alerts reads only the recent flagged payments.
CREATE INDEX ix_payment_unexpected ON michipey.payment (created_at DESC) WHERE is_unexpected;

-- The Worker also watches replaced and cancelled QRs while they can be paid: Pey cannot revoke a QR.
DROP INDEX michipey.ix_codi_qr_attempt_watch;
CREATE INDEX ix_codi_qr_attempt_watch ON michipey.codi_qr_attempt (expires_at) WHERE status <> 'PAID';
