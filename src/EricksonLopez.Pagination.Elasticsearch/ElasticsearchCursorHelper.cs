// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Elasticsearch;

/// <summary>
/// Provides methods for encoding and decoding Elasticsearch <c>search_after</c> sort tokens
/// with strict <see cref="FieldValue"/> type fidelity and optional Point-in-Time (PIT) binding.
/// </summary>
public static class ElasticsearchCursorHelper
{
    private const string TypedHeader = "FV2";
    private const string TypedWithPitHeader = "FV2P";
    private const char Separator = '\x1F';

    /// <summary>
    /// Gets or sets the default cursor encoder used when no explicit encoder is provided.
    /// Defaults to <see cref="HmacCursorEncoder.DevelopmentDefault"/>.
    /// </summary>
    /// <remarks>
    /// Prefer passing an explicit <see cref="ICursorEncoder"/> instance in production rather than mutating this static property.
    /// </remarks>
    public static ICursorEncoder DefaultEncoder { get; set; } = HmacCursorEncoder.DevelopmentDefault;

    /// <summary>
    /// Encodes an Elasticsearch sort array into an opaque pagination cursor string,
    /// preserving exact <see cref="FieldValue"/> type fidelity.
    /// </summary>
    /// <param name="sortFields">The sort values returned on a search hit.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <returns>An opaque cursor string, or <see langword="null"/> if <paramref name="sortFields"/> is empty.</returns>
    public static string? EncodeSort(IReadOnlyCollection<FieldValue>? sortFields, ICursorEncoder? encoder = null)
    {
        return EncodeSort(sortFields, pitId: null, encoder);
    }

    /// <summary>
    /// Encodes an Elasticsearch sort array and an optional Point-in-Time (PIT) identifier
    /// into a signed opaque pagination cursor string.
    /// </summary>
    /// <param name="sortFields">The sort values returned on a search hit.</param>
    /// <param name="pitId">An optional Elasticsearch Point-in-Time identifier to bind into the cursor.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <returns>An opaque cursor string, or <see langword="null"/> if <paramref name="sortFields"/> is empty.</returns>
    public static string? EncodeSort(
        IReadOnlyCollection<FieldValue>? sortFields,
        string? pitId,
        ICursorEncoder? encoder = null)
    {
        if (sortFields is null || sortFields.Count == 0)
        {
            return null;
        }

        var activeEncoder = encoder ?? DefaultEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        bool hasPit = !string.IsNullOrEmpty(pitId);
        var parts = new string[sortFields.Count + (hasPit ? 2 : 1)];
        int index = 0;
        if (hasPit)
        {
            parts[index++] = TypedWithPitHeader;
            parts[index++] = EscapeSegment(pitId!);
        }
        else
        {
            parts[index++] = TypedHeader;
        }

        foreach (var field in sortFields)
        {
            parts[index++] = FormatTypedFieldValue(field);
        }

        string joined = string.Join(Separator, parts);
        return activeEncoder.Encode(joined);
    }

    /// <summary>
    /// Decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements for <c>search_after</c>.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <returns>An array of <see cref="FieldValue"/> objects, or <see langword="null"/> if <paramref name="cursor"/> is <see langword="null"/> or empty.</returns>
    public static FieldValue[]? DecodeSort(string? cursor, ICursorEncoder? encoder = null)
    {
        return DecodeSortWithPit(cursor, encoder, acceptLegacyCursors: false).SortFields;
    }

    /// <summary>
    /// Decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements for <c>search_after</c>.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="acceptLegacyCursors">Whether to accept legacy untagged cursor payloads. Defaults to <see langword="false"/> in v3.0.0.</param>
    /// <returns>An array of <see cref="FieldValue"/> objects, or <see langword="null"/> if <paramref name="cursor"/> is <see langword="null"/> or empty.</returns>
    public static FieldValue[]? DecodeSort(string? cursor, ICursorEncoder? encoder, bool acceptLegacyCursors)
    {
        return DecodeSortWithPit(cursor, encoder, acceptLegacyCursors).SortFields;
    }

    /// <summary>
    /// Asynchronously decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements for <c>search_after</c>.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains an array of <see cref="FieldValue"/> objects, or <see langword="null"/> if <paramref name="cursor"/> is <see langword="null"/> or empty.
    /// </returns>
    public static async ValueTask<FieldValue[]?> DecodeSortAsync(
        string? cursor,
        ICursorEncoder? encoder = null,
        CancellationToken cancellationToken = default)
    {
        var (sortFields, _) = await DecodeSortWithPitAsync(cursor, encoder, acceptLegacyCursors: false, cancellationToken).ConfigureAwait(false);
        return sortFields;
    }

    /// <summary>
    /// Asynchronously decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements for <c>search_after</c>.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="acceptLegacyCursors">Whether to accept legacy untagged cursor payloads.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains an array of <see cref="FieldValue"/> objects, or <see langword="null"/> if <paramref name="cursor"/> is <see langword="null"/> or empty.
    /// </returns>
    public static async ValueTask<FieldValue[]?> DecodeSortAsync(
        string? cursor,
        ICursorEncoder? encoder,
        bool acceptLegacyCursors,
        CancellationToken cancellationToken = default)
    {
        var (sortFields, _) = await DecodeSortWithPitAsync(cursor, encoder, acceptLegacyCursors, cancellationToken).ConfigureAwait(false);
        return sortFields;
    }

    /// <summary>
    /// Decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements and an optional Point-in-Time identifier.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <returns>A tuple containing the decoded sort values and optional PIT identifier.</returns>
    public static (FieldValue[]? SortFields, string? PitId) DecodeSortWithPit(
        string? cursor,
        ICursorEncoder? encoder = null)
    {
        return DecodeSortWithPit(cursor, encoder, acceptLegacyCursors: false);
    }

    /// <summary>
    /// Decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements and an optional Point-in-Time identifier.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="acceptLegacyCursors">Whether to accept legacy untagged cursor payloads.</param>
    /// <returns>A tuple containing the decoded sort values and optional PIT identifier.</returns>
    public static (FieldValue[]? SortFields, string? PitId) DecodeSortWithPit(
        string? cursor,
        ICursorEncoder? encoder,
        bool acceptLegacyCursors)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return (null, null);
        }

        var activeEncoder = encoder ?? DefaultEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        string? decoded = activeEncoder.Decode(cursor);
        return ParseDecodedPayload(decoded, cursor, acceptLegacyCursors);
    }

    /// <summary>
    /// Asynchronously decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements and an optional Point-in-Time identifier.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded sort values and optional PIT identifier.
    /// </returns>
    public static ValueTask<(FieldValue[]? SortFields, string? PitId)> DecodeSortWithPitAsync(
        string? cursor,
        ICursorEncoder? encoder = null,
        CancellationToken cancellationToken = default)
    {
        return DecodeSortWithPitAsync(cursor, encoder, acceptLegacyCursors: false, cancellationToken);
    }

    /// <summary>
    /// Asynchronously decodes an opaque pagination cursor into Elasticsearch <see cref="FieldValue"/> elements and an optional Point-in-Time identifier.
    /// </summary>
    /// <param name="cursor">The opaque cursor string.</param>
    /// <param name="encoder">The cursor encoder to use, or <see langword="null"/> for default HMAC encoder.</param>
    /// <param name="acceptLegacyCursors">Whether to accept legacy untagged cursor payloads.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded sort values and optional PIT identifier.
    /// </returns>
    public static async ValueTask<(FieldValue[]? SortFields, string? PitId)> DecodeSortWithPitAsync(
        string? cursor,
        ICursorEncoder? encoder,
        bool acceptLegacyCursors,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return (null, null);
        }

        var activeEncoder = encoder ?? DefaultEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        string? decoded = await activeEncoder.DecodeAsync(cursor, cancellationToken).ConfigureAwait(false);
        return ParseDecodedPayload(decoded, cursor, acceptLegacyCursors);
    }

    private static (FieldValue[]? SortFields, string? PitId) ParseDecodedPayload(string? decoded, string opaqueCursor, bool acceptLegacyCursors = false)
    {
        if (string.IsNullOrEmpty(decoded))
        {
            return (null, null);
        }

        string[] parts = decoded.Split(Separator);
        if (parts.Length >= 2 && string.Equals(parts[0], TypedHeader, StringComparison.Ordinal))
        {
            var fieldValues = new FieldValue[parts.Length - 1];
            for (int i = 1; i < parts.Length; i++)
            {
                fieldValues[i - 1] = ParseTypedFieldValue(parts[i], opaqueCursor);
            }

            return (fieldValues, null);
        }

        if (parts.Length >= 3 && string.Equals(parts[0], TypedWithPitHeader, StringComparison.Ordinal))
        {
            string pitId = UnescapeSegment(parts[1]);
            var fieldValues = new FieldValue[parts.Length - 2];
            for (int i = 2; i < parts.Length; i++)
            {
                fieldValues[i - 2] = ParseTypedFieldValue(parts[i], opaqueCursor);
            }

            return (fieldValues, pitId);
        }

        if (!acceptLegacyCursors)
        {
            throw new InvalidPaginationCursorException(
                "Legacy untagged Elasticsearch cursor format is not accepted. Set acceptLegacyCursors = true to re-enable.",
                opaqueCursor);
        }

        // Legacy untagged cursor fallback (when explicitly opted in via acceptLegacyCursors = true)
        var legacyValues = new FieldValue[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string unescaped = UnescapeSegment(parts[i]);
            if (long.TryParse(unescaped, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                legacyValues[i] = FieldValue.Long(l);
            }
            else if (double.TryParse(unescaped, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            {
                legacyValues[i] = FieldValue.Double(d);
            }
            else if (bool.TryParse(unescaped, out bool b))
            {
                legacyValues[i] = FieldValue.Boolean(b);
            }
            else
            {
                legacyValues[i] = FieldValue.String(unescaped);
            }
        }

        return (legacyValues, null);
    }

    private static string FormatTypedFieldValue(FieldValue field)
    {
        return field.Kind switch
        {
            FieldValue.ValueKind.Null => "n:",
            FieldValue.ValueKind.Boolean when field.TryGetBool(out var b) && b.HasValue => b.Value ? "b:1" : "b:0",
            FieldValue.ValueKind.Long when field.TryGetLong(out var l) && l.HasValue => "l:" + l.Value.ToString(CultureInfo.InvariantCulture),
            FieldValue.ValueKind.Double when field.TryGetDouble(out var d) && d.HasValue => "d:" + d.Value.ToString("R", CultureInfo.InvariantCulture),
            FieldValue.ValueKind.String when field.TryGetString(out var s) => "s:" + EscapeSegment(s ?? string.Empty),
            _ => "s:" + EscapeSegment(field.ToString() ?? string.Empty)
        };
    }

    private static FieldValue ParseTypedFieldValue(string encodedField, string opaqueCursor)
    {
        if (encodedField == "n:")
        {
            return FieldValue.Null;
        }

        if (encodedField == "b:1")
        {
            return FieldValue.Boolean(true);
        }

        if (encodedField == "b:0")
        {
            return FieldValue.Boolean(false);
        }

        if (encodedField.StartsWith("l:", StringComparison.Ordinal))
        {
            var raw = encodedField.Substring(2);
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                throw new InvalidPaginationCursorException($"Invalid Int64 sort field value '{raw}' in cursor.", opaqueCursor);
            }

            return FieldValue.Long(l);
        }

        if (encodedField.StartsWith("d:", StringComparison.Ordinal))
        {
            var raw = encodedField.Substring(2);
            if (!double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double d))
            {
                throw new InvalidPaginationCursorException($"Invalid Double sort field value '{raw}' in cursor.", opaqueCursor);
            }

            return FieldValue.Double(d);
        }

        if (encodedField.StartsWith("s:", StringComparison.Ordinal))
        {
            return FieldValue.String(UnescapeSegment(encodedField.Substring(2)));
        }

        throw new InvalidPaginationCursorException("Unrecognized typed sort field prefix in Elasticsearch cursor.", opaqueCursor);
    }

    private static string EscapeSegment(string raw)
    {
        return raw.Replace("%", "%25", StringComparison.Ordinal).Replace("\x1F", "%1F", StringComparison.Ordinal);
    }

    private static string UnescapeSegment(string raw)
    {
        return raw.Replace("%1F", "\x1F", StringComparison.OrdinalIgnoreCase).Replace("%25", "%", StringComparison.Ordinal);
    }
}
