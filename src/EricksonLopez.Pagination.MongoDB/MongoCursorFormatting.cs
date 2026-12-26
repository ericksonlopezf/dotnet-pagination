// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.MongoDB;

internal static class MongoCursorFormatting
{
    public static string? FormatCursorValue<TKey>(TKey value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };
    }

    [RequiresUnreferencedCode("This method uses reflection to decode cursor keys which is not compatible with AOT.")]
    public static async ValueTask<(bool HasValue, TKey Value)> TryDecodeCursorAsync<TKey>(
        string? opaqueCursor,
        ICursorEncoder? cursorEncoder,
        ICursorDecoderRegistry effectiveDecoderRegistry,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(opaqueCursor))
        {
            return (false, default!);
        }

        var activeEncoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        string? decoded = await activeEncoder.DecodeAsync(opaqueCursor, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(decoded))
        {
            throw new InvalidPaginationCursorException("Decoded cursor is empty.", opaqueCursor);
        }

        var passthrough = new PreDecodedCursorEncoder(decoded);
        var tempParams = new CursorPaginationParameters { After = opaqueCursor };
        tempParams.TryDecodeAfter<TKey>(out var value, passthrough, effectiveDecoderRegistry);
        return (true, value!);
    }

    private sealed class PreDecodedCursorEncoder : ICursorEncoder
    {
        private readonly string _decoded;

        public PreDecodedCursorEncoder(string decoded)
        {
            _decoded = decoded;
        }

        public string? Encode(string? rawCursor) => rawCursor;

        public string? Decode(string? opaqueCursor) => _decoded;

        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => new ValueTask<string?>(_decoded);
    }
}
