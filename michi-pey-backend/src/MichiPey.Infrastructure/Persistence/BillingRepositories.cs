using Dapper;
using MichiPey.Application.Abstractions;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Infrastructure.Security;

namespace MichiPey.Infrastructure.Persistence;

// Every statement below is a static SQL constant with named parameters (Dapper). No SQL text is ever
// built from input: dynamic SQL is forbidden in this project (OWASP A05 Injection).

internal sealed class BillRepository(DbSession db) : IBillRepository
{
    private const string BillColumns = """
        id, created_by_user_id, receiving_bank_account_id, currency_code, title, total_amount, split_method, status,
        created_at, settled_at, cancelled_at, closed_at
        """;

    private const string InsertBill = """
        INSERT INTO michipey.bill (id, created_by_user_id, receiving_bank_account_id, currency_code, title, total_amount,
                                   split_method, status, created_at, updated_at)
        VALUES (@Id, @CreatedByUserId, @ReceivingBankAccountId, @CurrencyCode, @Title, @TotalAmount, @SplitMethod, @Status, @CreatedAt, @CreatedAt)
        """;

    private const string InsertParticipant = """
        INSERT INTO michipey.bill_participant (id, bill_id, position, label, share_amount, status, created_at, updated_at)
        VALUES (@Id, @BillId, @Position, @Label, @ShareAmount, @Status, @CreatedAt, @CreatedAt)
        """;

    private const string SelectBill = "SELECT " + BillColumns + " FROM michipey.bill WHERE id = @BillId";

    private const string SelectBillForUpdate = "SELECT " + BillColumns + " FROM michipey.bill WHERE id = @BillId FOR UPDATE";

    private const string SelectParticipants = """
        SELECT id, position, label, share_amount, status, paid_at
        FROM michipey.bill_participant WHERE bill_id = @BillId ORDER BY position
        """;

    private const string LockParticipant = """
        SELECT id FROM michipey.bill_participant WHERE id = @ParticipantId AND bill_id = @BillId FOR UPDATE
        """;

    private const string LockParticipants = """
        SELECT id FROM michipey.bill_participant WHERE bill_id = @BillId ORDER BY position FOR UPDATE
        """;

    private const string SelectBillIdOfParticipant = "SELECT bill_id FROM michipey.bill_participant WHERE id = @ParticipantId";

    private const string SelectIsCreatedBy = """
        SELECT EXISTS (SELECT 1 FROM michipey.bill WHERE id = @BillId AND created_by_user_id = @StaffUserId)
        """;

    // Uses ix_bill_created_by (created_by_user_id, created_at DESC) and the (bill_id, position) unique index.
    private const string SelectOpenByCreator = """
        SELECT b.id, b.title, b.status, b.currency_code, b.total_amount, b.split_method, b.created_at,
               COALESCE(SUM(p.share_amount) FILTER (WHERE p.status = 'PAID'), 0) AS paid_amount,
               COUNT(p.id)::int AS participant_count,
               (COUNT(p.id) FILTER (WHERE p.status = 'PAID'))::int AS paid_count
        FROM michipey.bill b
        JOIN michipey.bill_participant p ON p.bill_id = b.id
        WHERE b.created_by_user_id = @StaffUserId AND b.status = 'OPEN'
        GROUP BY b.id
        ORDER BY b.created_at DESC
        LIMIT @Limit
        """;

    private const string UpdateBill = """
        UPDATE michipey.bill
        SET status = @Status, settled_at = @SettledAt, cancelled_at = @CancelledAt, closed_at = @ClosedAt, updated_at = now()
        WHERE id = @Id
        """;

    private const string UpdateParticipant = """
        UPDATE michipey.bill_participant
        SET status = @Status, paid_at = @PaidAt, updated_at = now()
        WHERE id = @Id AND (status <> @Status OR paid_at IS DISTINCT FROM @PaidAt)
        """;

    public async Task AddAsync(Bill bill, CancellationToken cancellationToken)
    {
        await db.Connection.ExecuteAsync(new CommandDefinition(InsertBill, new
        {
            bill.Id,
            bill.CreatedByUserId,
            bill.ReceivingBankAccountId,
            bill.CurrencyCode,
            bill.Title,
            bill.TotalAmount,
            SplitMethod = Db.Text(bill.SplitMethod),
            Status = Db.Text(bill.Status),
            bill.CreatedAt,
        }, db.Transaction, cancellationToken: cancellationToken));

        await db.Connection.ExecuteAsync(new CommandDefinition(InsertParticipant, bill.Participants.Select(p => new
        {
            p.Id,
            BillId = bill.Id,
            Position = (short)p.Position,
            p.Label,
            p.ShareAmount,
            Status = Db.Text(p.Status),
            bill.CreatedAt,
        }), db.Transaction, cancellationToken: cancellationToken));
    }

    public Task<Bill?> GetAsync(Guid billId, CancellationToken cancellationToken) => ReadAsync(SelectBill, billId, cancellationToken);

    public Task<Bill?> GetLockedAsync(Guid billId, CancellationToken cancellationToken) => ReadAsync(SelectBillForUpdate, billId, cancellationToken);

    public async Task<bool> LockParticipantAsync(Guid billId, Guid participantId, CancellationToken cancellationToken) =>
        await db.Connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            LockParticipant, new { BillId = billId, ParticipantId = participantId }, db.Transaction, cancellationToken: cancellationToken)) is not null;

    public Task LockAllParticipantsAsync(Guid billId, CancellationToken cancellationToken) =>
        db.Connection.QueryAsync<Guid>(new CommandDefinition(LockParticipants, new { BillId = billId }, db.Transaction, cancellationToken: cancellationToken));

    public Task<bool> IsCreatedByAsync(Guid billId, Guid staffUserId, CancellationToken cancellationToken) =>
        db.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            SelectIsCreatedBy, new { BillId = billId, StaffUserId = staffUserId }, db.Transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<BillSummary>> ListOpenByCreatorAsync(Guid staffUserId, int limit, CancellationToken cancellationToken) =>
        [.. (await db.Connection.QueryAsync<BillSummaryRow>(new CommandDefinition(
            SelectOpenByCreator, new { StaffUserId = staffUserId, Limit = limit }, db.Transaction, cancellationToken: cancellationToken)))
            .Select(r => new BillSummary(
                r.Id, r.Title, r.Status, r.CurrencyCode, r.TotalAmount, r.PaidAmount, r.TotalAmount - r.PaidAmount, r.SplitMethod,
                r.ParticipantCount, r.PaidCount, Db.Utc(r.CreatedAt)))];

    public Task<Guid?> FindBillIdAsync(Guid participantId, CancellationToken cancellationToken) =>
        db.Connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            SelectBillIdOfParticipant, new { ParticipantId = participantId }, db.Transaction, cancellationToken: cancellationToken));

    public async Task SaveStateAsync(Bill bill, CancellationToken cancellationToken)
    {
        await db.Connection.ExecuteAsync(new CommandDefinition(UpdateBill, new
        {
            bill.Id,
            Status = Db.Text(bill.Status),
            bill.SettledAt,
            bill.CancelledAt,
            bill.ClosedAt,
        }, db.Transaction, cancellationToken: cancellationToken));

        await db.Connection.ExecuteAsync(new CommandDefinition(UpdateParticipant, bill.Participants.Select(p => new
        {
            p.Id,
            Status = Db.Text(p.Status),
            p.PaidAt,
        }), db.Transaction, cancellationToken: cancellationToken));
    }

    private async Task<Bill?> ReadAsync(string sql, Guid billId, CancellationToken cancellationToken)
    {
        var row = await db.Connection.QuerySingleOrDefaultAsync<BillRow>(new CommandDefinition(
            sql, new { BillId = billId }, db.Transaction, cancellationToken: cancellationToken));
        if (row is null)
        {
            return null;
        }

        var participants = await db.Connection.QueryAsync<ParticipantRow>(new CommandDefinition(
            SelectParticipants, new { BillId = billId }, db.Transaction, cancellationToken: cancellationToken));
        return Db.ToBill(row, participants);
    }
}

internal sealed class CodiQrAttemptRepository(DbSession db, FieldEncryptor encryptor) : ICodiQrAttemptRepository
{
    internal const string QrPurpose = "codi_qr_attempt.qr_string";

    private const string Columns = """
        a.id, a.participant_id, a.pey_codi_qr_id, a.qr_string_encrypted, a.encryption_key_version, a.amount_requested,
        a.pey_num_ref, a.status, a.issued_at, a.expires_at, a.burned_at, a.last_checked_at
        """;

    private const string Insert = """
        INSERT INTO michipey.codi_qr_attempt (id, participant_id, pey_codi_qr_id, qr_string_encrypted, encryption_key_version,
                                              amount_requested, pey_num_ref, status, issued_at, expires_at)
        VALUES (@Id, @ParticipantId, @PeyCodiQrId, @QrStringEncrypted, @EncryptionKeyVersion, @AmountRequested, @PeyNumRef,
                'ACTIVE', @IssuedAt, @ExpiresAt)
        """;

    private const string Update = """
        UPDATE michipey.codi_qr_attempt
        SET status = @Status,
            qr_string_encrypted = CASE WHEN @Status = 'ACTIVE' THEN qr_string_encrypted END,
            burned_at = @BurnedAt,
            last_checked_at = @LastCheckedAt
        WHERE id = @Id
        """;

    private const string SelectActiveForUpdate = "SELECT " + Columns + """
         FROM michipey.codi_qr_attempt a WHERE a.participant_id = @ParticipantId AND a.status = 'ACTIVE' FOR UPDATE
        """;

    private const string SelectActiveByBill = "SELECT " + Columns + """
         FROM michipey.codi_qr_attempt a JOIN michipey.bill_participant p ON p.id = a.participant_id
         WHERE p.bill_id = @BillId AND a.status = 'ACTIVE'
        """;

    private const string SelectLatestByBill = """
        SELECT a.participant_id, max(a.issued_at) AS issued_at
        FROM michipey.codi_qr_attempt a JOIN michipey.bill_participant p ON p.id = a.participant_id
        WHERE p.bill_id = @BillId
        GROUP BY a.participant_id
        """;

    private const string SelectLatest = "SELECT max(issued_at) FROM michipey.codi_qr_attempt WHERE participant_id = @ParticipantId";

    private const string SelectByPeyId = "SELECT " + Columns + " FROM michipey.codi_qr_attempt a WHERE a.pey_codi_qr_id = @PeyCodiQrId";

    private const string SelectForUpdate = "SELECT " + Columns + " FROM michipey.codi_qr_attempt a WHERE a.id = @AttemptId FOR UPDATE";

    private const string SelectOverdue = """
        SELECT a.id AS attempt_id, a.participant_id, p.bill_id
        FROM michipey.codi_qr_attempt a JOIN michipey.bill_participant p ON p.id = a.participant_id
        WHERE a.status = 'ACTIVE' AND a.expires_at <= @Now
        ORDER BY a.expires_at
        LIMIT @Limit
        """;

    private const string SelectDue = """
        SELECT a.id AS attempt_id, a.participant_id, p.bill_id
        FROM michipey.codi_qr_attempt a JOIN michipey.bill_participant p ON p.id = a.participant_id
        WHERE a.status <> 'PAID' AND (a.status = 'ACTIVE' OR a.expires_at > @ExpiredAfter)
          AND (a.last_checked_at IS NULL OR a.last_checked_at <= @CheckedBefore)
        ORDER BY a.last_checked_at NULLS FIRST, a.issued_at
        LIMIT @Limit
        """;

    private const string NextNumRef = "SELECT nextval('michipey.pey_num_ref_seq')";

    public Task AddAsync(CodiQrAttempt attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var encrypted = encryptor.Encrypt(attempt.QrString ?? throw new InvalidOperationException("A new attempt needs its QR text."), QrPurpose);
        return db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            attempt.Id,
            attempt.ParticipantId,
            attempt.PeyCodiQrId,
            QrStringEncrypted = encrypted.Data,
            EncryptionKeyVersion = encrypted.KeyVersion,
            attempt.AmountRequested,
            PeyNumRef = attempt.NumRef.Value,
            attempt.IssuedAt,
            attempt.ExpiresAt,
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public Task UpdateAsync(CodiQrAttempt attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return db.Connection.ExecuteAsync(new CommandDefinition(Update, new
        {
            attempt.Id,
            Status = Db.Text(attempt.Status),
            attempt.BurnedAt,
            attempt.LastCheckedAt,
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<CodiQrAttempt?> GetActiveForUpdateAsync(Guid participantId, CancellationToken cancellationToken) =>
        Map(await db.Connection.QuerySingleOrDefaultAsync<AttemptRow>(new CommandDefinition(
            SelectActiveForUpdate, new { ParticipantId = participantId }, db.Transaction, cancellationToken: cancellationToken)));

    public async Task<IReadOnlyList<CodiQrAttempt>> ListActiveByBillAsync(Guid billId, CancellationToken cancellationToken) =>
        [.. (await db.Connection.QueryAsync<AttemptRow>(new CommandDefinition(
            SelectActiveByBill, new { BillId = billId }, db.Transaction, cancellationToken: cancellationToken))).Select(r => Map(r)!)];

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetLatestIssuedAtByBillAsync(Guid billId, CancellationToken cancellationToken) =>
        (await db.Connection.QueryAsync<LatestIssueRow>(new CommandDefinition(
            SelectLatestByBill, new { BillId = billId }, db.Transaction, cancellationToken: cancellationToken)))
        .ToDictionary(r => r.ParticipantId, r => Db.Utc(r.IssuedAt));

    public async Task<DateTimeOffset?> GetLatestIssuedAtAsync(Guid participantId, CancellationToken cancellationToken) =>
        Db.Utc(await db.Connection.ExecuteScalarAsync<DateTime?>(new CommandDefinition(
            SelectLatest, new { ParticipantId = participantId }, db.Transaction, cancellationToken: cancellationToken)));

    public async Task<CodiQrAttempt?> FindByPeyIdAsync(string peyCodiQrId, CancellationToken cancellationToken) =>
        Map(await db.Connection.QuerySingleOrDefaultAsync<AttemptRow>(new CommandDefinition(
            SelectByPeyId, new { PeyCodiQrId = peyCodiQrId }, db.Transaction, cancellationToken: cancellationToken)));

    public async Task<CodiQrAttempt?> GetForUpdateAsync(Guid attemptId, CancellationToken cancellationToken) =>
        Map(await db.Connection.QuerySingleOrDefaultAsync<AttemptRow>(new CommandDefinition(
            SelectForUpdate, new { AttemptId = attemptId }, db.Transaction, cancellationToken: cancellationToken)));

    public async Task<IReadOnlyList<CodiQrAttemptRef>> ListOverdueActiveAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        [.. (await db.Connection.QueryAsync<AttemptRefRow>(new CommandDefinition(
            SelectOverdue, new { Now = now, Limit = limit }, db.Transaction, cancellationToken: cancellationToken)))
            .Select(r => new CodiQrAttemptRef(r.AttemptId, r.ParticipantId, r.BillId))];

    public async Task<IReadOnlyList<CodiQrAttemptRef>> ListDueForCheckAsync(DateTimeOffset now, QrTimings timings, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timings);
        var rows = await db.Connection.QueryAsync<AttemptRefRow>(new CommandDefinition(SelectDue, new
        {
            ExpiredAfter = now - timings.LateNoticeWindow,
            CheckedBefore = now - timings.CheckInterval,
            Limit = limit,
        }, db.Transaction, cancellationToken: cancellationToken));
        return [.. rows.Select(r => new CodiQrAttemptRef(r.AttemptId, r.ParticipantId, r.BillId))];
    }

    public Task<long> NextNumRefSequenceAsync(CancellationToken cancellationToken) =>
        db.Connection.ExecuteScalarAsync<long>(new CommandDefinition(NextNumRef, transaction: db.Transaction, cancellationToken: cancellationToken));

    private CodiQrAttempt? Map(AttemptRow? row) => row is null
        ? null
        : Db.ToAttempt(row, row.QrStringEncrypted is { } data ? encryptor.Decrypt(new EncryptedValue(data, row.EncryptionKeyVersion), QrPurpose) : null);
}
