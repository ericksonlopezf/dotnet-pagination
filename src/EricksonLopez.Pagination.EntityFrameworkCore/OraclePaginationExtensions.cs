// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EricksonLopez.Pagination.EntityFrameworkCore;

/// <summary>
/// Provides Oracle-specific optimization helpers for pagination.
/// </summary>
public static partial class OraclePaginationExtensions
{
    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*$")]
    private static partial Regex IdentifierRegex();

    /// <summary>
    /// Retrieves the approximate total count of rows in an Oracle table using database table statistics.
    /// </summary>
    /// <remarks>
    /// Multi-tenant security warning: <c>USER_TABLES.NUM_ROWS</c> and <c>ALL_TABLES.NUM_ROWS</c>
    /// reflect global table-level statistics gathered by <c>DBMS_STATS</c> and ignore Oracle Virtual Private
    /// Database (VPD) / Real Application Security policies and tenant predicates. Never use this method in
    /// shared-table multi-tenant endpoints where exposing cross-tenant row counts violates tenant isolation.
    /// </remarks>
    /// <param name="dbContext">The EF Core database context.</param>
    /// <param name="tableName">The name of the table in Oracle.</param>
    /// <param name="schemaName">An optional schema owner name.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the approximate row count.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="tableName"/> or <paramref name="schemaName"/> is invalid.</exception>
    public static async Task<long> GetOracleApproximateCountAsync(
        this DbContext dbContext,
        string tableName,
        string? schemaName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        if (string.IsNullOrWhiteSpace(tableName)) throw new ArgumentException("Table name is required.", nameof(tableName));

        if (!IdentifierRegex().IsMatch(tableName))
            throw new ArgumentException("Table name contains invalid characters. Only [a-zA-Z_][a-zA-Z0-9_]* identifiers are supported.", nameof(tableName));
        if (!string.IsNullOrEmpty(schemaName) && !IdentifierRegex().IsMatch(schemaName))
            throw new ArgumentException("Schema name contains invalid characters. Only [a-zA-Z_][a-zA-Z0-9_]* identifiers are supported.", nameof(schemaName));

        var conn = dbContext.Database.GetDbConnection();
        var wasClosed = conn.State == ConnectionState.Closed;
        if (wasClosed)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        long finalCount;
        try
        {
            var cmd = conn.CreateCommand();
            await using (cmd.ConfigureAwait(false))
            {
                if (string.IsNullOrEmpty(schemaName))
                {
                    cmd.CommandText = "SELECT NVL(NUM_ROWS, 0) FROM USER_TABLES WHERE TABLE_NAME = UPPER(:tableName)";
                    var pTable = cmd.CreateParameter();
                    pTable.ParameterName = "tableName";
                    pTable.Value = tableName;
                    cmd.Parameters.Add(pTable);
                }
                else
                {
                    cmd.CommandText = "SELECT NVL(NUM_ROWS, 0) FROM ALL_TABLES WHERE OWNER = UPPER(:schemaName) AND TABLE_NAME = UPPER(:tableName)";
                    var pSchema = cmd.CreateParameter();
                    pSchema.ParameterName = "schemaName";
                    pSchema.Value = schemaName;
                    cmd.Parameters.Add(pSchema);

                    var pTable = cmd.CreateParameter();
                    pTable.ParameterName = "tableName";
                    pTable.Value = tableName;
                    cmd.Parameters.Add(pTable);
                }

                var currentTx = dbContext.Database.CurrentTransaction?.GetDbTransaction();
                if (currentTx != null)
                {
                    cmd.Transaction = currentTx;
                }

                var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                var count = result == null || result is DBNull
                    ? 0L
                    : Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
                finalCount = count < 0 ? 0L : count;
            }
        }
        finally
        {
            if (wasClosed)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        return finalCount;
    }
}





