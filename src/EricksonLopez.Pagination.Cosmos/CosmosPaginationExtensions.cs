// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Azure.Cosmos;

namespace EricksonLopez.Pagination.Cosmos;

/// <summary>
/// Provides pagination extension methods for Azure Cosmos DB.
/// </summary>
public static class CosmosPaginationExtensions
{
    private const int EncoderSafeSegmentLimit = 8_192;
    private const int ChunkPayloadSize = 3_072;
    private const int MaxOpaqueCursorLength = 1_048_576;
    private const int MaxDecompressedBytes = 1_048_576;
    private const int MaxChunkCount = 256;
    private const string CompressedPrefix = "$CMP1$:";
    private const string RawEnvelopePrefix = "$RAW1$:";
    private const string ChunkPrefix = "$CHK1$:";
    private const char ChunkSeparator = '~';

    /// <summary>
    /// Gets or sets the default cursor encoder used when no explicit encoder is provided.
    /// Defaults to <see cref="HmacCursorEncoder.DevelopmentDefault"/>.
    /// </summary>
    /// <remarks>
    /// Prefer passing an explicit <see cref="ICursorEncoder"/> parameter or using the <see cref="IServiceProvider"/>
    /// overload in production rather than mutating this static property.
    /// </remarks>
    public static ICursorEncoder DefaultEncoder { get; set; } = HmacCursorEncoder.DevelopmentDefault;

    /// <summary>
    /// Executes a Cosmos DB query and returns a cursor-based paged list using continuation tokens.
    /// Preserves binary compatibility with existing callers.
    /// </summary>
    /// <typeparam name="T">The type of the item.</typeparam>
    /// <param name="container">The Cosmos DB container.</param>
    /// <param name="queryDefinition">The query definition to execute.</param>
    /// <param name="parameters">The pagination parameters containing continuation token information.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="container"/> or <paramref name="queryDefinition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="NotSupportedException">Backward pagination (<see cref="CursorPaginationParameters.Last"/> or <see cref="CursorPaginationParameters.Before"/>) is requested.</exception>
    public static Task<ICursorPagedList<T>> ToCursorPagedListAsync<T>(
        this Container container,
        QueryDefinition queryDefinition,
        CursorPaginationParameters parameters,
        int? maxPageSize = null,
        CancellationToken cancellationToken = default)
    {
        return ToCursorPagedListAsync<T>(container, queryDefinition, parameters, cursorEncoder: null, maxPageSize, cancellationToken);
    }

    /// <summary>
    /// Executes a Cosmos DB query and returns a cursor-based paged list using continuation tokens and the specified cursor encoder.
    /// </summary>
    /// <typeparam name="T">The type of the item.</typeparam>
    /// <param name="container">The Cosmos DB container.</param>
    /// <param name="queryDefinition">The query definition to execute.</param>
    /// <param name="parameters">The pagination parameters containing continuation token information.</param>
    /// <param name="cursorEncoder">The cursor encoder to sign and verify continuation tokens. If <see langword="null"/>, defaults to <see cref="DefaultEncoder"/>.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="container"/> or <paramref name="queryDefinition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="NotSupportedException">Backward pagination (<see cref="CursorPaginationParameters.Last"/> or <see cref="CursorPaginationParameters.Before"/>) is requested.</exception>
    public static async Task<ICursorPagedList<T>> ToCursorPagedListAsync<T>(
        this Container container,
        QueryDefinition queryDefinition,
        CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder,
        int? maxPageSize = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(container);

        ArgumentNullException.ThrowIfNull(queryDefinition);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        // Cosmos DB continuation tokens are forward-only; reject backward pagination explicitly.
        if (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before))
        {
            throw new NotSupportedException(
                "Backward pagination (Last/Before) is not supported by the Cosmos DB provider. " +
                "Cosmos DB continuation tokens are forward-only. Use forward pagination (First/After) only.");
        }

        var requestedSize = parameters.First ?? 10;
        var effectivePageSize = maxPageSize.HasValue ? Math.Min(requestedSize, maxPageSize.Value) : requestedSize;

        var requestOptions = new QueryRequestOptions
        {
            MaxItemCount = effectivePageSize
        };

        var activeEncoder = cursorEncoder ?? DefaultEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        string? continuationToken = null;
        if (!string.IsNullOrWhiteSpace(parameters.After))
        {
            continuationToken = await DecodeContinuationTokenAsync(activeEncoder, parameters.After, cancellationToken).ConfigureAwait(false);
        }

        using var feedIterator = container.GetItemQueryIterator<T>(
            queryDefinition,
            continuationToken: continuationToken,
            requestOptions: requestOptions);

        var items = new List<T>();
        string? nextContinuationToken = null;
        string? previousContinuationToken = continuationToken;

        // Cross-partition Cosmos queries can return empty FeedResponses with a non-null ContinuationToken;
        // continue draining until items are found, no more results remain, or the token stops advancing.
        while (feedIterator.HasMoreResults)
        {
            var response = await feedIterator.ReadNextAsync(cancellationToken).ConfigureAwait(false);
            items.AddRange(response);
            nextContinuationToken = response.ContinuationToken;

            if (items.Count > 0 ||
                nextContinuationToken is null ||
                string.Equals(nextContinuationToken, previousContinuationToken, StringComparison.Ordinal))
            {
                break;
            }

            previousContinuationToken = nextContinuationToken;
        }

        var endCursor = EncodeContinuationToken(activeEncoder, nextContinuationToken);
        var hasNextPage = nextContinuationToken is not null;

        return CursorPagedList<T>.Create(
            items: items,
            startCursor: null,
            endCursor: endCursor,
            hasPreviousPage: !string.IsNullOrWhiteSpace(parameters.After),
            hasNextPage: hasNextPage);
    }

    /// <summary>
    /// Executes a Cosmos DB query and resolves <see cref="ICursorEncoder"/> from the provided <see cref="IServiceProvider"/>.
    /// </summary>
    /// <typeparam name="T">The type of the item.</typeparam>
    /// <param name="container">The Cosmos DB container.</param>
    /// <param name="queryDefinition">The query definition to execute.</param>
    /// <param name="parameters">The pagination parameters containing continuation token information.</param>
    /// <param name="serviceProvider">The service provider used to resolve an optional <see cref="ICursorEncoder"/>; falls back to <see cref="DefaultEncoder"/> if absent.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor-paginated list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="container"/> or <paramref name="queryDefinition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="NotSupportedException">Backward pagination (<see cref="CursorPaginationParameters.Last"/> or <see cref="CursorPaginationParameters.Before"/>) is requested.</exception>
    public static Task<ICursorPagedList<T>> ToCursorPagedListAsync<T>(
        this Container container,
        QueryDefinition queryDefinition,
        CursorPaginationParameters parameters,
        IServiceProvider serviceProvider,
        int? maxPageSize = null,
        CancellationToken cancellationToken = default)
    {
        var encoder = serviceProvider?.GetService(typeof(ICursorEncoder)) as ICursorEncoder;
        return ToCursorPagedListAsync<T>(container, queryDefinition, parameters, encoder, maxPageSize, cancellationToken);
    }

    private static string? EncodeContinuationToken(ICursorEncoder encoder, string? continuationToken)
    {
        if (string.IsNullOrEmpty(continuationToken))
        {
            return null;
        }

        string? direct = encoder.Encode(continuationToken);
        if (direct is null || direct.Length <= EncoderSafeSegmentLimit)
        {
            return direct;
        }

        string payload = CompressIfSmaller(continuationToken);
        string? singleEnvelope = encoder.Encode(payload);
        if (singleEnvelope is not null && singleEnvelope.Length <= EncoderSafeSegmentLimit)
        {
            return singleEnvelope;
        }

        int totalChunks = (payload.Length + ChunkPayloadSize - 1) / ChunkPayloadSize;
        if (totalChunks > MaxChunkCount)
        {
            throw new InvalidOperationException($"Cosmos continuation token exceeds maximum supported chunk count of {MaxChunkCount}.");
        }

        string batchId = Guid.NewGuid().ToString("N");
        var encodedChunks = new string[totalChunks];
        for (int i = 0; i < totalChunks; i++)
        {
            int start = i * ChunkPayloadSize;
            int length = Math.Min(ChunkPayloadSize, payload.Length - start);
            string slice = payload.Substring(start, length);
            string chunkPayload = string.Create(CultureInfo.InvariantCulture, $"{ChunkPrefix}{batchId}:{i}/{totalChunks}:{slice}");
            encodedChunks[i] = encoder.Encode(chunkPayload)
                ?? throw new InvalidOperationException("Cursor encoder returned null for a non-empty continuation token chunk.");
        }

        return string.Join(ChunkSeparator, encodedChunks);
    }

    private static async ValueTask<string?> DecodeContinuationTokenAsync(
        ICursorEncoder encoder,
        string opaqueCursor,
        CancellationToken cancellationToken)
    {
        if (opaqueCursor.Length > MaxOpaqueCursorLength)
        {
            throw new InvalidPaginationCursorException(
                $"The Cosmos cursor exceeds the maximum allowed length of {MaxOpaqueCursorLength} characters.",
                TruncatePreview(opaqueCursor));
        }

        if (opaqueCursor.Contains(ChunkSeparator, StringComparison.Ordinal))
        {
            string[] chunks = opaqueCursor.Split(ChunkSeparator);
            if (chunks.Length == 0 || chunks.Length > MaxChunkCount)
            {
                throw new InvalidPaginationCursorException(
                    "The chunked Cosmos continuation cursor is invalid.",
                    TruncatePreview(opaqueCursor));
            }

            string? expectedBatchId = null;
            var assembled = new StringBuilder();

            for (int i = 0; i < chunks.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(chunks[i]))
                {
                    throw new InvalidPaginationCursorException(
                        "The chunked Cosmos continuation cursor contains an empty segment.",
                        TruncatePreview(opaqueCursor));
                }

                string? decodedChunk = await encoder.DecodeAsync(chunks[i], cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(decodedChunk) || !TryParseChunk(decodedChunk, out var batchId, out var index, out var total, out var slice))
                {
                    throw new InvalidPaginationCursorException(
                        "The chunked Cosmos continuation cursor format is invalid.",
                        TruncatePreview(opaqueCursor));
                }

                expectedBatchId ??= batchId;
                if (!string.Equals(batchId, expectedBatchId, StringComparison.Ordinal) ||
                    index != i ||
                    total != chunks.Length)
                {
                    throw new InvalidPaginationCursorException(
                        "The chunked Cosmos continuation cursor failed sequence integrity validation.",
                        TruncatePreview(opaqueCursor));
                }

                assembled.Append(slice);
            }

            return UnwrapPayload(assembled.ToString(), opaqueCursor);
        }

        string? decoded = await encoder.DecodeAsync(opaqueCursor, cancellationToken).ConfigureAwait(false);
        return decoded is null ? null : UnwrapPayload(decoded, opaqueCursor);
    }

    private static string CompressIfSmaller(string rawToken)
    {
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(rawToken);
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            brotli.Write(utf8Bytes, 0, utf8Bytes.Length);
        }

        string compressedCandidate = CompressedPrefix + Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length);
        return compressedCandidate.Length < rawToken.Length + RawEnvelopePrefix.Length
            ? compressedCandidate
            : RawEnvelopePrefix + rawToken;
    }

    private static string UnwrapPayload(string payload, string opaqueCursor)
    {
        if (payload.StartsWith(CompressedPrefix, StringComparison.Ordinal))
        {
            string base64 = payload.Substring(CompressedPrefix.Length);
            try
            {
                byte[] compressed = Convert.FromBase64String(base64);
                using var input = new MemoryStream(compressed);
                using var brotli = new BrotliStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                byte[] buffer = new byte[4096];
                int totalRead = 0;
                int read;
                while ((read = brotli.Read(buffer, 0, buffer.Length)) > 0)
                {
                    totalRead += read;
                    if (totalRead > MaxDecompressedBytes)
                    {
                        throw new InvalidPaginationCursorException(
                            $"The decompressed Cosmos continuation token exceeds {MaxDecompressedBytes} bytes.",
                            TruncatePreview(opaqueCursor));
                    }
                    output.Write(buffer, 0, read);
                }

                return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or InvalidOperationException)
            {
                throw new InvalidPaginationCursorException(
                    "The compressed Cosmos continuation cursor is malformed.",
                    TruncatePreview(opaqueCursor),
                    ex);
            }
        }

        if (payload.StartsWith(RawEnvelopePrefix, StringComparison.Ordinal))
        {
            return payload.Substring(RawEnvelopePrefix.Length);
        }

        return payload;
    }

    private static bool TryParseChunk(
        string chunk,
        out string batchId,
        out int index,
        out int total,
        out string slice)
    {
        batchId = string.Empty;
        index = -1;
        total = -1;
        slice = string.Empty;

        if (!chunk.StartsWith(ChunkPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        int batchStart = ChunkPrefix.Length;
        int firstColon = chunk.IndexOf(':', batchStart);
        if (firstColon <= batchStart)
        {
            return false;
        }

        int secondColon = chunk.IndexOf(':', firstColon + 1);
        if (secondColon == -1)
        {
            return false;
        }

        batchId = chunk.Substring(batchStart, firstColon - batchStart);
        string indexPart = chunk.Substring(firstColon + 1, secondColon - firstColon - 1);
        int slash = indexPart.IndexOf('/');
        if (slash == -1)
        {
            return false;
        }

        if (!int.TryParse(indexPart.AsSpan(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out index) ||
            !int.TryParse(indexPart.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out total))
        {
            return false;
        }

        slice = chunk.Substring(secondColon + 1);
        return true;
    }

    private static string TruncatePreview(string value)
    {
        return value.Length > 256 ? string.Concat(value.AsSpan(0, 256), "...") : value;
    }
}




