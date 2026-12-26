// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Dapper;

/// <summary>
/// Provides extension methods for <see cref="IDbConnection"/> to execute cursor-paginated
/// queries using Dapper.
/// </summary>
public static class DbConnectionCursorExtensions
{
    /// <summary>
    /// Executes a cursor-paginated SQL query and returns a <see cref="CursorPagedList{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type to map each row to.</typeparam>
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <param name="connection">The database connection to execute the query against.</param>
    /// <param name="sql">The SQL query string.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="keySelector">A function that extracts the raw cursor value from each result item.</param>
    /// <param name="cursorDecoder">An optional function to convert the decoded cursor string to <typeparamref name="TKey"/>.</param>
    /// <param name="param">Additional user-defined query parameters.</param>
    /// <param name="transaction">An optional database transaction.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="commandType">An optional command type.</param>
    /// <param name="defaultPageSize">The fallback page size if not provided by the parameters.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="factory">An optional factory used to instantiate the paginated list.</param>
    /// <param name="decoderRegistry">An optional registry for AOT decoders.</param>
    /// <param name="autoReverse">A value indicating whether to reverse results in-memory during backward pagination.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="InvalidOperationException">The cursor value cannot be converted to <typeparamref name="TKey"/>.</exception>
    public static async Task<ICursorPagedList<T>> ToCursorPagedListAsync<T, TKey>(
        this IDbConnection connection,
        string sql,
        CursorPaginationParameters parameters,
        Func<T, TKey> keySelector,
        Func<string, TKey>? cursorDecoder = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorPagedListFactory? factory = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        bool autoReverse = true,
        CancellationToken cancellationToken = default)
    {

        factory ??= DefaultPagedListFactory.Instance;
        var dynParams = new DynamicParameters(param);
        var actualMaxPageSize = maxPageSize ?? PaginationSettings.MaxPageSize;
        var pageSize = System.Math.Min(parameters.GetPageSize(defaultPageSize), actualMaxPageSize);
        dynParams.Add("__Pagination_Limit__", pageSize == int.MaxValue ? int.MaxValue : pageSize + 1);

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));

        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        object? afterVal = null;
        if (!string.IsNullOrEmpty(parameters.After))
        {
            afterVal = await DecodeCursorAsync(parameters.After, encoder, cursorDecoder, decoderRegistry, cancellationToken).ConfigureAwait(false);
        }

        object? beforeVal = null;
        if (!string.IsNullOrEmpty(parameters.Before))
        {
            beforeVal = await DecodeCursorAsync(parameters.Before, encoder, cursorDecoder, decoderRegistry, cancellationToken).ConfigureAwait(false);
        }

        dynParams.Add("Cursor", NormalizeCursorParameterForConnection(connection, isBackward ? beforeVal : afterVal));

        var items = await connection.QueryAsync<T>(
            new CommandDefinition(sql, dynParams, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        // Dapper.AsList() uses Dapper's internal knowledge of the collection type to avoid a
        // redundant ToList() copy. This is safer than `items as List<T> ?? items.ToList()`
        // which would silently allocate if Dapper's internal return type ever changes.
        var list = items.AsList();

        bool hasPreviousPage;
        bool hasNextPage;

        var hasMore = list.Count > pageSize;
        if (hasMore)
        {
            // Sentinel is always the last element returned from the DB.
            list.RemoveAt(list.Count - 1);
        }

        if (isBackward)
        {
            // Reverse the list in-memory to restore the natural forward order.
            if (autoReverse)
            {
                list.Reverse();
            }

            hasPreviousPage = hasMore;
            hasNextPage = !string.IsNullOrEmpty(parameters.Before);
        }
        else
        {
            hasPreviousPage = !string.IsNullOrEmpty(parameters.After);
            hasNextPage = hasMore;
        }

        // Variables computed above
        var startCursor = list.Count > 0 ? encoder.Encode(FormatNullableCursorKey(keySelector(list[0]))) : null;
        var endCursor = list.Count > 0 ? encoder.Encode(FormatNullableCursorKey(keySelector(list[list.Count - 1]))) : null;

        return factory.CreateCursorPagedList(list, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    /// <summary>
    /// Executes a composite cursor-based paginated SQL query with two keys and returns a <see cref="CursorPagedList{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type to map each row to.</typeparam>
    /// <typeparam name="TKey1">The type of the primary sort column.</typeparam>
    /// <typeparam name="TKey2">The type of the secondary tie-breaker sort column.</typeparam>
    /// <param name="connection">The database connection to execute the query against.</param>
    /// <param name="sql">The SQL query string.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="keySelector">A function extracting the composite key from each item.</param>
    /// <param name="cursorDecoder">An optional function to decode the composite cursor string.</param>
    /// <param name="param">Additional user-defined query parameters.</param>
    /// <param name="transaction">An optional database transaction.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="commandType">An optional command type.</param>
    /// <param name="defaultPageSize">The fallback page size if not provided by the parameters.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="factory">An optional factory used to instantiate the paginated list.</param>
    /// <param name="autoReverse">A value indicating whether to reverse results in-memory during backward pagination.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="InvalidOperationException">The composite cursor cannot be decoded or parsed.</exception>
    public static async Task<ICursorPagedList<T>> ToCursorPagedListAsync<T, TKey1, TKey2>(
        this IDbConnection connection,
        string sql,
        CursorPaginationParameters parameters,
        Func<T, (TKey1, TKey2)> keySelector,
        Func<string, (TKey1, TKey2)>? cursorDecoder = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorPagedListFactory? factory = null,
        bool autoReverse = true,
        CancellationToken cancellationToken = default)
    {

        factory ??= DefaultPagedListFactory.Instance;
        var dynParams = new DynamicParameters(param);
        var actualMaxPageSize = maxPageSize ?? PaginationSettings.MaxPageSize;
        var pageSize = System.Math.Min(parameters.GetPageSize(defaultPageSize), actualMaxPageSize);
        dynParams.Add("__Pagination_Limit__", pageSize == int.MaxValue ? int.MaxValue : pageSize + 1);

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        if (isBackward)
        {
            if (!string.IsNullOrEmpty(parameters.Before))
            {
                var decoded = await DecodeCompositeCursorAsync(parameters.Before, encoder, cursorDecoder, cancellationToken).ConfigureAwait(false);
                dynParams.Add("Cursor1", NormalizeCursorParameterForConnection(connection, decoded.Item1));
                dynParams.Add("Cursor2", NormalizeCursorParameterForConnection(connection, decoded.Item2));
            }
            else
            {
                dynParams.Add("Cursor1", null);
                dynParams.Add("Cursor2", null);
            }
        }
        else
        {
            if (!string.IsNullOrEmpty(parameters.After))
            {
                var decoded = await DecodeCompositeCursorAsync(parameters.After, encoder, cursorDecoder, cancellationToken).ConfigureAwait(false);
                dynParams.Add("Cursor1", NormalizeCursorParameterForConnection(connection, decoded.Item1));
                dynParams.Add("Cursor2", NormalizeCursorParameterForConnection(connection, decoded.Item2));
            }
            else
            {
                dynParams.Add("Cursor1", null);
                dynParams.Add("Cursor2", null);
            }
        }

        var items = await connection.QueryAsync<T>(
            new CommandDefinition(sql, dynParams, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        var list = items.AsList();
        var hasMore = list.Count > pageSize;
        if (hasMore) list.RemoveAt(list.Count - 1);
        if (isBackward && autoReverse) list.Reverse();

        var hasPreviousPage = isBackward ? hasMore : !string.IsNullOrEmpty(parameters.After);
        var hasNextPage = isBackward ? !string.IsNullOrEmpty(parameters.Before) : hasMore;

        string? startCursor = null;
        string? endCursor = null;

        if (list.Count > 0)
        {
            var firstKeys = keySelector(list[0]);
            var lastKeys = keySelector(list[^1]);
            var firstK1 = FormatCursorKey(firstKeys.Item1).Replace("%", "%25").Replace("|", "%7C");
            var firstK2 = FormatCursorKey(firstKeys.Item2).Replace("%", "%25").Replace("|", "%7C");
            var lastK1 = FormatCursorKey(lastKeys.Item1).Replace("%", "%25").Replace("|", "%7C");
            var lastK2 = FormatCursorKey(lastKeys.Item2).Replace("%", "%25").Replace("|", "%7C");
            startCursor = encoder.Encode($"{firstK1}|{firstK2}");
            endCursor = encoder.Encode($"{lastK1}|{lastK2}");
        }

        return factory.CreateCursorPagedList(list, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    /// <summary>
    /// Executes a cursor-paginated SQL query and streams the results asynchronously.
    /// </summary>
    /// <typeparam name="T">The type to map each row to.</typeparam>
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <param name="connection">The database connection to execute the query against.</param>
    /// <param name="sql">The SQL query string.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="keySelector">A function that extracts the raw cursor value from each result item.</param>
    /// <param name="cursorDecoder">An optional function to convert the decoded cursor string to <typeparamref name="TKey"/>.</param>
    /// <param name="param">Additional user-defined query parameters.</param>
    /// <param name="transaction">An optional database transaction.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="commandType">An optional command type.</param>
    /// <param name="defaultPageSize">The fallback page size if not provided by the parameters.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="decoderRegistry">An optional registry for AOT decoders.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An async stream yielding entities sequentially.</returns>
    /// <exception cref="InvalidOperationException">Backward pagination is requested for streaming, or the cursor cannot be decoded.</exception>
    public static async IAsyncEnumerable<T> ToCursorPagedAsyncEnumerable<T, TKey>(
        this IDbConnection connection,
        string sql,
        CursorPaginationParameters parameters,
        Func<T, TKey> keySelector,
        Func<string, TKey>? cursorDecoder = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var dynParams = new DynamicParameters(param);
        var actualMaxPageSize = maxPageSize ?? PaginationSettings.MaxPageSize;
        var pageSize = System.Math.Min(parameters.GetPageSize(defaultPageSize), actualMaxPageSize);
        dynParams.Add("__Pagination_Limit__", pageSize);

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        if (isBackward)
        {
            throw new InvalidOperationException("Streaming is not supported when paginating backwards because it requires materializing the result set to reverse it.");
        }

        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        object? afterVal = null;
        if (!string.IsNullOrEmpty(parameters.After))
        {
            afterVal = await DecodeCursorAsync(parameters.After, encoder, cursorDecoder, decoderRegistry, cancellationToken).ConfigureAwait(false);
        }

        dynParams.Add("Cursor", NormalizeCursorParameterForConnection(connection, afterVal));

        using var reader = await connection.ExecuteReaderAsync(
            new CommandDefinition(sql, dynParams, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        var rowParser = reader.GetRowParser<T>();

        var dbReader = (System.Data.Common.DbDataReader)reader;
        while (await dbReader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return rowParser(reader);
        }
    }

    // Helpers

    private static async Task<TKey> DecodeCursorAsync<TKey>(
        string encodedCursor,
        ICursorEncoder encoder,
        Func<string, TKey>? cursorDecoder,
        ICursorDecoderRegistry? decoderRegistry,
        CancellationToken cancellationToken)
    {
        var decoded = await encoder.DecodeAsync(encodedCursor, cancellationToken).ConfigureAwait(false);
        if (decoded is null)
        {
            throw new InvalidOperationException(
                $"The cursor value '{encodedCursor}' could not be decoded. " +
                "Ensure the cursor was produced by this library and has not been tampered with.");
        }

        if (cursorDecoder is not null)
        {
            return cursorDecoder(decoded);
        }

        if (decoderRegistry?.TryGetDecoder<TKey>(out var registeredDecoder) == true && registeredDecoder != null)
        {
            return registeredDecoder(decoded);
        }

        return ParseCursorValue<TKey>(decoded, nameof(cursorDecoder));
    }

    private static async Task<(TKey1, TKey2)> DecodeCompositeCursorAsync<TKey1, TKey2>(
        string encodedCursor,
        ICursorEncoder encoder,
        Func<string, (TKey1, TKey2)>? cursorDecoder,
        CancellationToken cancellationToken)
    {
        var decoded = await encoder.DecodeAsync(encodedCursor, cancellationToken).ConfigureAwait(false);
        if (decoded is null)
        {
            throw new InvalidOperationException($"The cursor value '{encodedCursor}' could not be decoded.");
        }

        if (cursorDecoder is not null)
        {
            return cursorDecoder(decoded);
        }

        var parts = decoded.Split('|');
        if (parts.Length != 2)
        {
            throw new InvalidOperationException($"Expected 2 parts in composite cursor, got {parts.Length}.");
        }

        var p1 = parts[0].Replace("%7C", "|", StringComparison.OrdinalIgnoreCase).Replace("%25", "%", StringComparison.OrdinalIgnoreCase);
        var p2 = parts[1].Replace("%7C", "|", StringComparison.OrdinalIgnoreCase).Replace("%25", "%", StringComparison.OrdinalIgnoreCase);

        var k1 = ParseCursorValue<TKey1>(p1, nameof(cursorDecoder));
        var k2 = ParseCursorValue<TKey2>(p2, nameof(cursorDecoder));

        return (k1, k2);
    }

    private static object? NormalizeCursorParameterForConnection(IDbConnection connection, object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (connection.GetType().Name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            if (value is DateTime dt)
            {
                var normalized = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : dt;
                return normalized.ToString("O", CultureInfo.InvariantCulture);
            }
            if (value is DateTimeOffset dto) return dto.ToString("O", CultureInfo.InvariantCulture);
        }

        return value;
    }

    private static string? FormatNullableCursorKey<TKey>(TKey key) => key is null ? null : FormatCursorKey(key);

    private static string FormatCursorKey<TKey>(TKey key) => key switch
    {
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        DateOnly dateOnly => dateOnly.ToString("O", CultureInfo.InvariantCulture),
        TimeOnly timeOnly => timeOnly.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => key?.ToString() ?? string.Empty
    };

    private static TKey ParseCursorValue<TKey>(string raw, string decoderParamName)
    {
        try
        {
            if (typeof(TKey) == typeof(int) && int.TryParse(raw, CultureInfo.InvariantCulture, out var intResult)) return Unsafe.As<int, TKey>(ref intResult);
            if (typeof(TKey) == typeof(long) && long.TryParse(raw, CultureInfo.InvariantCulture, out var longResult)) return Unsafe.As<long, TKey>(ref longResult);
            if (typeof(TKey) == typeof(Guid) && Guid.TryParse(raw, out var guidResult)) return Unsafe.As<Guid, TKey>(ref guidResult);
            if (typeof(TKey) == typeof(DateTimeOffset) && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtoResult)) return Unsafe.As<DateTimeOffset, TKey>(ref dtoResult);
            if (typeof(TKey) == typeof(DateTime) && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtResult)) return Unsafe.As<DateTime, TKey>(ref dtResult);
            if (typeof(TKey) == typeof(DateOnly) && DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateResult)) return Unsafe.As<DateOnly, TKey>(ref dateResult);
            if (typeof(TKey) == typeof(TimeOnly) && TimeOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timeResult)) return Unsafe.As<TimeOnly, TKey>(ref timeResult);
            if (typeof(TKey) == typeof(TimeSpan) && TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var tsResult)) return Unsafe.As<TimeSpan, TKey>(ref tsResult);
            if (typeof(TKey).IsEnum) return (TKey)Enum.Parse(typeof(TKey), raw, ignoreCase: true);
            if (typeof(TKey) == typeof(string)) return Unsafe.As<string, TKey>(ref raw);

            return (TKey)Convert.ChangeType(raw, typeof(TKey), CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"Could not convert the decoded cursor value '{raw}' to type '{typeof(TKey).Name}'. " +
                $"Provide a '{decoderParamName}' delegate for types that require custom parsing " +
                $"(e.g., DateTimeOffset, complex composite keys).",
                ex);
        }
    }
    /// <summary>
    /// Streams all records matching the query sequentially by automatically paginating through keyset chunks.
    /// </summary>
    /// <typeparam name="T">The type to map each row to.</typeparam>
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <param name="connection">The database connection to execute queries against.</param>
    /// <param name="sql">The SQL query string.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="keySelector">A function that extracts the raw cursor value from each result item.</param>
    /// <param name="cursorDecoder">An optional function to convert the decoded cursor string to <typeparamref name="TKey"/>.</param>
    /// <param name="param">Additional user-defined query parameters.</param>
    /// <param name="transaction">An optional database transaction.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="commandType">An optional command type.</param>
    /// <param name="chunkSize">The page chunk size to retrieve per batch.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="decoderRegistry">An optional registry for AOT decoders.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An async stream yielding entities sequentially across all chunks.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="chunkSize"/> is less than or equal to zero.</exception>
    /// <exception cref="InvalidOperationException">Backward pagination is requested for streaming, the cursor cannot be decoded, or the batch boundary key fails to advance.</exception>
    public static async IAsyncEnumerable<T> ToStreamingAsyncEnumerable<T, TKey>(
        this IDbConnection connection,
        string sql,
        CursorPaginationParameters parameters,
        Func<T, TKey> keySelector,
        Func<string, TKey>? cursorDecoder = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        int chunkSize = 1000,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var dynParams = new DynamicParameters(param);
        dynParams.Add("__Pagination_Limit__", chunkSize);

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        if (isBackward)
        {
            throw new InvalidOperationException("Streaming is not supported when paginating backwards.");
        }

        object? currentCursorVal = null;
        bool hasCurrentCursor = false;
        if (!string.IsNullOrEmpty(parameters.After))
        {
            currentCursorVal = await DecodeCursorAsync(parameters.After, encoder, cursorDecoder, decoderRegistry, cancellationToken).ConfigureAwait(false);
            hasCurrentCursor = true;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            dynParams.Add("Cursor", NormalizeCursorParameterForConnection(connection, currentCursorVal));

            var items = await connection.QueryAsync<T>(
                new CommandDefinition(sql, dynParams, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))
                .ConfigureAwait(false);

            var list = items.AsList();
            foreach (var item in list)
            {
                yield return item;
            }

            if (list.Count < chunkSize)
            {
                break;
            }

            var lastItem = list[list.Count - 1];
            object? nextCursorVal = keySelector(lastItem);
            if (hasCurrentCursor && Equals(currentCursorVal, nextCursorVal))
            {
                throw new InvalidOperationException(
                    "Keyset streaming stalled because the batch boundary cursor key did not advance. Ensure the ORDER BY includes a unique tie-breaker column.");
            }
            currentCursorVal = nextCursorVal;
            hasCurrentCursor = true;
        }
    }

    /// <summary>
    /// Streams all records matching the query sequentially by automatically paginating through 2-column keyset chunks.
    /// </summary>
    /// <typeparam name="T">The type to map each row to.</typeparam>
    /// <typeparam name="TKey1">The type of the primary cursor key.</typeparam>
    /// <typeparam name="TKey2">The type of the secondary tie-breaker cursor key.</typeparam>
    /// <param name="connection">The database connection to execute queries against.</param>
    /// <param name="sql">The SQL query string.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="key1Selector">A function that extracts the first key component from each result item.</param>
    /// <param name="key2Selector">A function that extracts the second key component from each result item.</param>
    /// <param name="cursorDecoder">An optional function to convert the decoded cursor string to composite keys.</param>
    /// <param name="param">Additional user-defined query parameters.</param>
    /// <param name="transaction">An optional database transaction.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="commandType">An optional command type.</param>
    /// <param name="chunkSize">The page chunk size to retrieve per batch.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="decoderRegistry">An optional registry for AOT decoders.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An async stream yielding entities sequentially across all chunks.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="chunkSize"/> is less than or equal to zero.</exception>
    /// <exception cref="InvalidOperationException">Backward pagination is requested for streaming, the composite cursor cannot be decoded, or the batch boundary keys fail to advance.</exception>
    public static async IAsyncEnumerable<T> ToStreamingAsyncEnumerable<T, TKey1, TKey2>(
        this IDbConnection connection,
        string sql,
        CursorPaginationParameters parameters,
        Func<T, TKey1> key1Selector,
        Func<T, TKey2> key2Selector,
        Func<string, (TKey1, TKey2)>? cursorDecoder = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        int chunkSize = 1000,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var dynParams = new DynamicParameters(param);
        dynParams.Add("__Pagination_Limit__", chunkSize);

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        if (isBackward)
        {
            throw new InvalidOperationException("Streaming is not supported when paginating backwards.");
        }

        object? cursor1Val = null;
        object? cursor2Val = null;
        bool hasCurrentCursor = false;

        if (!string.IsNullOrEmpty(parameters.After))
        {
            var tuple = await DecodeCompositeCursorAsync(parameters.After, encoder, cursorDecoder, cancellationToken).ConfigureAwait(false);
            cursor1Val = tuple.Item1;
            cursor2Val = tuple.Item2;
            hasCurrentCursor = true;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            dynParams.Add("Cursor1", NormalizeCursorParameterForConnection(connection, cursor1Val));
            dynParams.Add("Cursor2", NormalizeCursorParameterForConnection(connection, cursor2Val));

            var items = await connection.QueryAsync<T>(
                new CommandDefinition(sql, dynParams, transaction, commandTimeout, commandType, cancellationToken: cancellationToken))
                .ConfigureAwait(false);

            var list = items.AsList();
            foreach (var item in list)
            {
                yield return item;
            }

            if (list.Count < chunkSize)
            {
                break;
            }

            var lastItem = list[list.Count - 1];
            object? nextK1 = key1Selector(lastItem);
            object? nextK2 = key2Selector(lastItem);
            if (hasCurrentCursor && Equals(cursor1Val, nextK1) && Equals(cursor2Val, nextK2))
            {
                throw new InvalidOperationException(
                    "Keyset streaming stalled because the batch boundary composite cursor keys did not advance. Ensure the ORDER BY includes a unique tie-breaker column.");
            }
            cursor1Val = nextK1;
            cursor2Val = nextK2;
            hasCurrentCursor = true;
        }
    }
}




