using System.Reflection;
using DbUp;
using DbUp.Engine.Output;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MichiPey.Infrastructure.Persistence;

/// <summary>
/// Applies the versioned scripts of <c>db/migrations</c> (embedded in this assembly) with DbUp. Runs with the
/// owner role from <c>MichiPey.Tools migrate</c> and from the integration tests; the API and the Worker
/// never change the schema.
/// </summary>
public static partial class DatabaseMigrator
{
    private const string ScriptPrefix = "MichiPey.Migrations.";
    private const string CreateSchema = "CREATE SCHEMA IF NOT EXISTS michipey";

    /// <summary>Applies pending scripts; each one runs in its own transaction.</summary>
    /// <param name="connectionString">Owner connection string.</param>
    /// <param name="logger">Logger.</param>
    /// <returns>Names of the scripts applied now.</returns>
    /// <exception cref="InvalidOperationException">A script failed (the database keeps the scripts applied before it).</exception>
    public static IReadOnlyList<string> Migrate(string connectionString, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        using (var connection = new NpgsqlConnection(connectionString))
        {
            connection.Open();
            using var command = new NpgsqlCommand(CreateSchema, connection);
            command.ExecuteNonQuery();
        }

        var upgrader = DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScriptsEmbeddedInAssembly(Assembly.GetExecutingAssembly(), name => name.StartsWith(ScriptPrefix, StringComparison.Ordinal))
            .JournalToPostgresqlTable("michipey", "schema_versions")
            .WithTransactionPerScript()
            .WithVariablesDisabled()
            .LogTo(new DbUpLogger(logger))
            .Build();

        var result = upgrader.PerformUpgrade();
        if (!result.Successful)
        {
            throw new InvalidOperationException($"Migration {result.ErrorScript?.Name} failed.", result.Error);
        }

        var applied = result.Scripts.Select(s => s.Name[ScriptPrefix.Length..]).ToList();
        LogApplied(logger, applied.Count == 0 ? "none (up to date)" : string.Join(", ", applied));
        return applied;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations applied: {Scripts}")]
    private static partial void LogApplied(ILogger logger, string scripts);

    private sealed class DbUpLogger(ILogger logger) : IUpgradeLog
    {
        public void LogTrace(string format, params object[] args) => logger.LogTrace(format, args);

        public void LogDebug(string format, params object[] args) => logger.LogDebug(format, args);

        public void LogInformation(string format, params object[] args) => logger.LogInformation(format, args);

        public void LogWarning(string format, params object[] args) => logger.LogWarning(format, args);

        public void LogError(string format, params object[] args) => logger.LogError(format, args);

        public void LogError(Exception ex, string format, params object[] args) => logger.LogError(ex, format, args);
    }
}
