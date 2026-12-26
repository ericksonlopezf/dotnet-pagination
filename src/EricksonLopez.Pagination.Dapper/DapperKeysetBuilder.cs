// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Dapper;

/// <summary>
/// Provides a fluent builder for multi-column keyset pagination queries executed via Dapper.
/// </summary>
/// <typeparam name="T">The type to map each row to.</typeparam>
public sealed class DapperKeysetBuilder<T>
{
    private readonly IDbConnection _connection;
    private readonly CursorPaginationParameters _parameters;
    private readonly CursorSqlBuilder _sqlBuilder = new();

    private ICursorEncoder? _cursorEncoder;
    private ICursorPagedListFactory? _factory;
    private object? _param;
    private IDbTransaction? _transaction;
    private int? _commandTimeout;
    private CommandType? _commandType;
    private int _defaultPageSize = 10;
    private int? _maxPageSize;
    private bool _autoReverse = true;
    private string? _tenantId;

    // Multi-column cursor support: list of (selector, param name) pairs
    private readonly List<Func<T, string?>> _cursorColumnSelectors = new();
    private Func<string[], object?>[]? _cursorColumnDecoders;

    /// <summary>
    /// Initializes a new instance of the <see cref="DapperKeysetBuilder{T}"/> class for the specified connection and pagination parameters.
    /// </summary>
    /// <param name="connection">The database connection to execute queries against.</param>
    /// <param name="parameters">The cursor pagination parameters defining the window and direction.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public DapperKeysetBuilder(IDbConnection connection, CursorPaginationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(connection);
        // CursorPaginationParameters is a struct — no null check needed.
        _connection = connection;
        _parameters = parameters;
    }

    /// <summary>
    /// Specifies the column projection list for the SELECT clause.
    /// </summary>
    /// <param name="columns">The column list to select.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="columns"/> contains invalid or unsafe projection tokens.</exception>
    public DapperKeysetBuilder<T> Select([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string columns)
    {
        _sqlBuilder.Select(columns);
        return this;
    }

    /// <summary>
    /// Specifies the source table or view expression for the FROM clause.
    /// </summary>
    /// <param name="table">The table or view expression.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="table"/> is empty, whitespace, too long, or contains invalid SQL identifier characters.</exception>
    public DapperKeysetBuilder<T> From([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string table)
    {
        _sqlBuilder.From(table);
        return this;
    }

    /// <summary>
    /// Specifies the base filter predicate for the WHERE clause.
    /// </summary>
    /// <param name="condition">The SQL filter condition.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="condition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="condition"/> is empty, unbalanced, contains comments, semicolons, or forbidden SQL keywords.</exception>
    public DapperKeysetBuilder<T> Where([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string condition)
    {
        _sqlBuilder.Where(condition);
        return this;
    }

    /// <summary>
    /// Specifies the primary sorting column and direction for keyset pagination.
    /// </summary>
    /// <param name="column">The column name to sort by.</param>
    /// <param name="direction">The sorting direction.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is invalid or exceeds maximum length.</exception>
    public DapperKeysetBuilder<T> OrderBy([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string column, SortDirection direction = SortDirection.Ascending)
    {
        _sqlBuilder.OrderBy(column, direction);
        return this;
    }

    /// <summary>
    /// Specifies a secondary sorting column and direction for tie-breaking in keyset pagination.
    /// </summary>
    /// <param name="column">The column name to sort by.</param>
    /// <param name="direction">The sorting direction.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is invalid or exceeds maximum length.</exception>
    /// <exception cref="InvalidOperationException"><see cref="OrderBy"/> has not been called prior to this method.</exception>
    public DapperKeysetBuilder<T> ThenBy([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string column, SortDirection direction = SortDirection.Ascending)
    {
        _sqlBuilder.ThenBy(column, direction);
        return this;
    }

    /// <summary>
    /// Specifies the target SQL database dialect for query generation.
    /// </summary>
    /// <param name="dialect">The target database dialect.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentException">An existing WHERE condition is invalid for the specified <paramref name="dialect"/>.</exception>
    public DapperKeysetBuilder<T> UseDialect(DatabaseDialect dialect)
    {
        _sqlBuilder.UseDialect(dialect);
        return this;
    }

    /// <summary>
    /// Specifies the selector functions used to extract cursor key string values from each item.
    /// </summary>
    /// <param name="selectors">One selector per keyset column, in order.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="selectors"/> is empty.</exception>
    public DapperKeysetBuilder<T> WithCursorColumns(params Func<T, string?>[] selectors)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        if (selectors.Length == 0)
            throw new ArgumentException("At least one cursor column selector must be provided.", nameof(selectors));
        _cursorColumnSelectors.Clear();
        _cursorColumnSelectors.AddRange(selectors);
        return this;
    }

    /// <summary>
    /// Specifies the decoder functions used to transform raw cursor parts into typed Dapper parameters.
    /// </summary>
    /// <param name="decoders">One decoder per keyset column, in order.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decoders"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="decoders"/> is empty.</exception>
    public DapperKeysetBuilder<T> WithCursorDecoder(params Func<string[], object?>[] decoders)
    {
        ArgumentNullException.ThrowIfNull(decoders);
        if (decoders.Length == 0)
            throw new ArgumentException("At least one cursor decoder must be provided.", nameof(decoders));
        _cursorColumnDecoders = decoders;
        return this;
    }

    /// <summary>
    /// Configures additional user-defined SQL parameters.
    /// </summary>
    /// <param name="param">An object or anonymous type containing SQL parameter values.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    public DapperKeysetBuilder<T> WithParam(object? param)
    {
        _param = param;
        return this;
    }

    /// <summary>
    /// Configures the database transaction for the query.
    /// </summary>
    /// <param name="transaction">The active transaction, or <see langword="null"/>.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    public DapperKeysetBuilder<T> WithTransaction(IDbTransaction? transaction)
    {
        _transaction = transaction;
        return this;
    }

    /// <summary>
    /// Configures the command timeout in seconds.
    /// </summary>
    /// <param name="commandTimeout">The command timeout duration in seconds.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    public DapperKeysetBuilder<T> WithCommandTimeout(int commandTimeout)
    {
        _commandTimeout = commandTimeout;
        return this;
    }

    /// <summary>
    /// Configures the command type.
    /// </summary>
    /// <param name="commandType">The command type to execute.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    public DapperKeysetBuilder<T> WithCommandType(CommandType commandType)
    {
        _commandType = commandType;
        return this;
    }

    /// <summary>
    /// Configures the default page size when none is specified in parameters.
    /// </summary>
    /// <param name="defaultPageSize">The fallback page size.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultPageSize"/> is less than 1.</exception>
    public DapperKeysetBuilder<T> WithDefaultPageSize(int defaultPageSize)
    {
        if (defaultPageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(defaultPageSize), "Default page size must be at least 1.");
        _defaultPageSize = defaultPageSize;
        return this;
    }

    /// <summary>
    /// Configures the maximum allowed page size.
    /// </summary>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    public DapperKeysetBuilder<T> WithMaxPageSize(int maxPageSize)
    {
        if (maxPageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), "Max page size must be at least 1.");
        _maxPageSize = maxPageSize;
        return this;
    }

    /// <summary>
    /// Binds cursors to a specific tenant identifier, unconditionally rejecting legacy or cross-tenant cursors.
    /// </summary>
    /// <param name="tenantId">The non-empty tenant identifier.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is null or whitespace.</exception>
    public DapperKeysetBuilder<T> WithTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        _tenantId = tenantId;
        return this;
    }

    /// <summary>
    /// Configures the cursor encoder for signing and verifying cursors.
    /// </summary>
    /// <param name="encoder">The cursor encoder implementation.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="encoder"/> is <see langword="null"/>.</exception>
    public DapperKeysetBuilder<T> WithEncoder(ICursorEncoder encoder)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        _cursorEncoder = encoder;
        return this;
    }

    /// <summary>
    /// Configures whether backward pagination results are automatically reversed in-memory.
    /// </summary>
    /// <param name="autoReverse">A value indicating whether to automatically reverse backward pages.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    public DapperKeysetBuilder<T> WithAutoReverse(bool autoReverse)
    {
        _autoReverse = autoReverse;
        return this;
    }

    /// <summary>
    /// Configures the factory used to instantiate cursor paged lists.
    /// </summary>
    /// <param name="factory">The custom factory implementation.</param>
    /// <returns>The current <see cref="DapperKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    public DapperKeysetBuilder<T> WithFactory(ICursorPagedListFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
        return this;
    }

    /// <summary>
    /// Builds the SQL query and executes it against the database, returning a cursor-paged list.
    /// </summary>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="InvalidOperationException">Cursor column selectors are not configured, do not match ORDER BY columns, or SQL generation is invalid.</exception>
    /// <exception cref="InvalidPaginationCursorException">The supplied cursor is malformed, violates multi-tenant isolation, or does not match the expected column count.</exception>
    public async Task<ICursorPagedList<T>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (_cursorColumnSelectors.Count == 0)
            throw new InvalidOperationException(
                "No cursor column selectors configured. Call WithCursorColumns() before ExecuteAsync().");

        if (_cursorColumnSelectors.Count != _sqlBuilder.OrderByCount)
        {
            throw new InvalidOperationException(
                $"The number of cursor column selectors ({_cursorColumnSelectors.Count}) must match the number of ORDER BY columns in the query ({_sqlBuilder.OrderByCount}).");
        }

        var factory = _factory ?? DefaultPagedListFactory.Instance;
        var encoder = _cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var actualMaxPageSize = _maxPageSize ?? PaginationSettings.MaxPageSize;
        var pageSize = System.Math.Min(_parameters.GetPageSize(_defaultPageSize), actualMaxPageSize);

        var dynParams = new DynamicParameters(_param);
        dynParams.Add("__Pagination_Limit__", pageSize == int.MaxValue ? int.MaxValue : pageSize + 1);

        var isBackward = !_parameters.First.HasValue && (_parameters.Last.HasValue || !string.IsNullOrEmpty(_parameters.Before));

        // Decode cursor and inject named Dapper parameters (Cursor, Cursor0, Cursor1, ...)
        string? rawCursor = isBackward ? _parameters.Before : _parameters.After;
        await InjectCursorParamsAsync(rawCursor, encoder, dynParams, cancellationToken).ConfigureAwait(false);

        var sql = _sqlBuilder.Build(_parameters);

        var items = await _connection.QueryAsync<T>(
            new CommandDefinition(sql, dynParams, _transaction, _commandTimeout, _commandType,
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        var list = items.AsList();
        var hasMore = list.Count > pageSize;
        if (hasMore) list.RemoveAt(list.Count - 1);
        if (isBackward && _autoReverse) list.Reverse();

        var hasPreviousPage = isBackward ? hasMore : !string.IsNullOrEmpty(_parameters.After);
        var hasNextPage = isBackward ? !string.IsNullOrEmpty(_parameters.Before) : hasMore;

        string? startCursor = null;
        string? endCursor = null;

        if (list.Count > 0)
        {
            startCursor = encoder.Encode(BuildCursorString(list[0]));
            endCursor = encoder.Encode(BuildCursorString(list[list.Count - 1]));
        }

        return factory.CreateCursorPagedList(list, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    private string BuildCursorString(T item)
    {
        string payload;
        if (_cursorColumnSelectors.Count == 1)
        {
            var raw = _cursorColumnSelectors[0](item) ?? string.Empty;
            payload = raw.Replace("%", "%25").Replace("|", "%7C");
        }
        else
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _cursorColumnSelectors.Count; i++)
            {
                if (i > 0) sb.Append('|');
                var raw = _cursorColumnSelectors[i](item) ?? string.Empty;
                raw = raw.Replace("%", "%25").Replace("|", "%7C");
                sb.Append(raw);
            }
            payload = sb.ToString();
        }

        if (!string.IsNullOrEmpty(_tenantId))
        {
            return $"D|v2|{ComputeTenantFingerprint(_tenantId, _cursorColumnSelectors.Count)}|{payload}";
        }

        return payload;
    }

    private static string ComputeTenantFingerprint(string tenantId, int columnCount)
    {
        unchecked
        {
            uint hash = 2166136261;
            const uint prime = 16777619;
            var input = $"cols:{columnCount}|tenant:{tenantId}";
            foreach (char c in input)
            {
                hash ^= c;
                hash *= prime;
            }
            return hash.ToString("X8", CultureInfo.InvariantCulture);
        }
    }

    // Decodes rawCursor (if non-null) and injects typed Cursor / Cursor0 / Cursor1 ... parameters
    // into dynParams. Injects null values when rawCursor is null/empty or when decoding yields null.
    private async Task InjectCursorParamsAsync(string? rawCursor, ICursorEncoder encoder, DynamicParameters dynParams, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(rawCursor))
        {
            // No cursor — inject null placeholders so the SQL compiles without conditional logic
            InjectNullCursorParams(dynParams);
            return;
        }

        string? decoded = null;
        try
        {
            decoded = await encoder.DecodeAsync(rawCursor, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException)
        {
            throw new InvalidPaginationCursorException(
                "The cursor format is invalid or has been tampered with.", rawCursor, ex);
        }

        if (decoded is null)
        {
            if (!string.IsNullOrEmpty(_tenantId))
            {
                throw new InvalidPaginationCursorException(
                    "Legacy or unreadable cursors are forbidden when multi-tenant isolation is active.", rawCursor);
            }

            InjectNullCursorParams(dynParams);
            return;
        }

        string payload = decoded;
        if (!string.IsNullOrEmpty(_tenantId))
        {
            var expectedPrefix = $"D|v2|{ComputeTenantFingerprint(_tenantId, _cursorColumnSelectors.Count)}|";
            if (!decoded.StartsWith(expectedPrefix, StringComparison.Ordinal))
            {
                throw new InvalidPaginationCursorException(
                    "Legacy v1 or unprefixed cursors are forbidden when multi-tenant isolation is active, or the cursor belongs to a different tenant.",
                    rawCursor);
            }

            payload = decoded.Substring(expectedPrefix.Length);
        }
        else if (decoded.StartsWith("D|v2|", StringComparison.Ordinal))
        {
            throw new InvalidPaginationCursorException(
                "Tenant-scoped cursor cannot be decoded without WithTenant() configured.", rawCursor);
        }

        // Split by column delimiter '|' first, then restore percent-encoded characters in each part
        var parts = payload.Split('|');
        if (parts.Length != _cursorColumnSelectors.Count)
        {
            throw new InvalidPaginationCursorException(
                $"Cursor contains {parts.Length} column values, but keyset builder expects {_cursorColumnSelectors.Count}.",
                rawCursor);
        }

        for (int p = 0; p < parts.Length; p++)
        {
            parts[p] = parts[p].Replace("%7C", "|", StringComparison.OrdinalIgnoreCase)
                               .Replace("%25", "%", StringComparison.OrdinalIgnoreCase);
        }

        for (int i = 0; i < _cursorColumnSelectors.Count; i++)
        {
            var paramName = _cursorColumnSelectors.Count == 1 ? "Cursor" : $"Cursor{i}";
            object? value;
            if (_cursorColumnDecoders != null && i < _cursorColumnDecoders.Length)
            {
                value = _cursorColumnDecoders[i](parts);
            }
            else
            {
                // Fallback: return as string — the caller's SQL must cast as needed
                value = parts[i];
            }

            dynParams.Add(paramName, value);
        }
    }

    private void InjectNullCursorParams(DynamicParameters dynParams)
    {
        for (int i = 0; i < _cursorColumnSelectors.Count; i++)
        {
            var paramName = _cursorColumnSelectors.Count == 1 ? "Cursor" : $"Cursor{i}";
            dynParams.Add(paramName, null);
        }
    }
}




