using Dapper;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MichiPey.Infrastructure.Persistence;

/// <summary>
/// Registers the business's receiving bank account (owner role, from <c>MichiPey.Tools seed-bank-account</c>).
/// The application role can only read this table.
/// </summary>
public sealed class BankAccountAdministration(IOptions<DatabaseOptions> options)
{
    private const string Upsert = """
        INSERT INTO michipey.business_bank_account (id, pey_bank_account_id, alias, is_default)
        VALUES (@Id, @PeyBankAccountId, @Alias, false)
        ON CONFLICT (pey_bank_account_id) DO UPDATE SET alias = EXCLUDED.alias, updated_at = now()
        """;

    private const string ClearDefault = "UPDATE michipey.business_bank_account SET is_default = false, updated_at = now() WHERE is_default";

    private const string SetDefault = """
        UPDATE michipey.business_bank_account SET is_default = true, updated_at = now() WHERE pey_bank_account_id = @PeyBankAccountId
        """;

    /// <summary>Creates or renames the account and makes it the default one.</summary>
    /// <param name="peyBankAccountId">Pey's <c>bankAccountId</c>.</param>
    /// <param name="alias">Display name.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task UpsertDefaultAsync(string peyBankAccountId, string alias, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(peyBankAccountId);
        await using var connection = new NpgsqlConnection(options.Value.ToConnectionString("michipey-tools"));
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var parameters = new { Id = Guid.CreateVersion7(), PeyBankAccountId = peyBankAccountId.Trim(), Alias = string.IsNullOrWhiteSpace(alias) ? "Cuenta principal" : alias.Trim() };
        await connection.ExecuteAsync(new CommandDefinition(Upsert, parameters, transaction, cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(ClearDefault, transaction: transaction, cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(SetDefault, parameters, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }
}
