// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines a contract for encoding and decoding opaque pagination cursors.
/// </summary>
public interface ICursorEncoder
{
    /// <summary>
    /// Encodes a raw cursor string into an opaque cursor string.
    /// </summary>
    /// <param name="rawCursor">The raw cursor value to encode.</param>
    /// <returns>The opaque, encoded cursor string, or <see langword="null"/> if the input is null or empty.</returns>
    string? Encode(string? rawCursor);

    /// <summary>
    /// Decodes an opaque cursor string back into its raw value.
    /// </summary>
    /// <param name="opaqueCursor">The opaque cursor string to decode.</param>
    /// <returns>The raw, decoded cursor value, or <see langword="null"/> if the input is null or empty.</returns>
    /// <exception cref="InvalidPaginationCursorException"><paramref name="opaqueCursor"/> is malformed or cannot be decoded.</exception>
    string? Decode(string? opaqueCursor);

    /// <summary>
    /// Asynchronously decodes an opaque cursor string back into its raw value,
    /// supporting non-blocking replay protection stores.
    /// </summary>
    /// <param name="opaqueCursor">The opaque cursor string to decode.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the raw, decoded cursor value, or <see langword="null"/> if the input is null or empty.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException"><paramref name="opaqueCursor"/> is malformed or cannot be decoded.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> has been canceled.</exception>
    ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new ValueTask<string?>(Decode(opaqueCursor));
    }
}
