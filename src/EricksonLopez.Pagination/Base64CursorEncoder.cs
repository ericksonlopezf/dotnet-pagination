// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers.Text;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

/// <summary>
/// Encapsulates a Base64-based cursor encoder that transforms cursor strings into URL-safe Base64 representations.
/// </summary>
public sealed class Base64CursorEncoder : ICursorEncoder
{
    private const int MaxEncodedCursorLength = 16_384;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Gets the singleton default instance of <see cref="Base64CursorEncoder"/>.
    /// </summary>
    public static Base64CursorEncoder Default { get; } = new();

    /// <inheritdoc/>
    public string? Encode(string? rawCursor)
    {
        if (string.IsNullOrEmpty(rawCursor)) return null;

        int maxByteCount = Encoding.UTF8.GetMaxByteCount(rawCursor.Length);
        byte[]? rentedArray = null;

        Span<byte> byteBuffer = maxByteCount <= 1024
            ? stackalloc byte[maxByteCount]
            : GetRentedArray(maxByteCount, out rentedArray);

        try
        {
            int bytesWritten = Encoding.UTF8.GetBytes(rawCursor, byteBuffer);
            var utf8Data = byteBuffer.Slice(0, bytesWritten);
            return Base64Url.EncodeToString(utf8Data);
        }
        finally
        {
            if (rentedArray != null)
                System.Buffers.ArrayPool<byte>.Shared.Return(rentedArray);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidPaginationCursorException"><paramref name="opaqueCursor"/> is not a valid Base64Url-encoded UTF-8 string or exceeds the maximum permitted length.</exception>
    public string? Decode(string? opaqueCursor)
    {
        if (string.IsNullOrWhiteSpace(opaqueCursor)) return null;

        if (opaqueCursor.Length > MaxEncodedCursorLength)
        {
            var preview = string.Concat(opaqueCursor.AsSpan(0, 256), "...");
            throw new InvalidPaginationCursorException(
                $"The cursor exceeds the maximum allowed length of {MaxEncodedCursorLength} characters.",
                preview);
        }

        try
        {
            int maxByteCount = Base64Url.GetMaxDecodedLength(opaqueCursor.Length);
            byte[]? rentedArray = null;

            Span<byte> byteBuffer = maxByteCount <= 1024
                ? stackalloc byte[maxByteCount]
                : GetRentedArray(maxByteCount, out rentedArray);

            try
            {
                var operationStatus = Base64Url.DecodeFromChars(
                    opaqueCursor.AsSpan(),
                    byteBuffer,
                    out _,
                    out int bytesWritten);

                if (operationStatus != System.Buffers.OperationStatus.Done)
                {
                    throw new FormatException($"Base64Url decode failed with status {operationStatus}");
                }

                return StrictUtf8.GetString(byteBuffer.Slice(0, bytesWritten));
            }
            finally
            {
                if (rentedArray != null)
                    System.Buffers.ArrayPool<byte>.Shared.Return(rentedArray);
            }
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
        {
            throw new InvalidPaginationCursorException(
                "The cursor value could not be decoded from Base64Url. " +
                "Ensure the cursor was produced by this library and has not been tampered with.",
                opaqueCursor,
                ex);
        }
    }

    /// <inheritdoc/>
    public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<string?>(cancellationToken);
        }

        try
        {
            return new ValueTask<string?>(Decode(opaqueCursor));
        }
        catch (Exception ex)
        {
            return ValueTask.FromException<string?>(ex);
        }
    }

    private static Span<byte> GetRentedArray(int length, out byte[] rentedArray)
    {
        rentedArray = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
        return rentedArray;
    }
}
