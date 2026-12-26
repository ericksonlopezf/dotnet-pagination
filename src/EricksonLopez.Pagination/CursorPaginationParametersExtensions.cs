// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

/// <summary>
/// Provides extension methods for decoding cursors from <see cref="CursorPaginationParameters"/>.
/// </summary>
public static class CursorPaginationParametersExtensions
{
    /// <summary>
    /// Decodes and parses the forward pagination cursor into the specified value type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The value type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns>The decoded <typeparamref name="TKey"/> value, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static TKey? DecodeAfter<TKey>(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
        where TKey : struct
    {
        return Decode<TKey>(parameters.After, cursorEncoder, decoderRegistry);
    }

    /// <summary>
    /// Decodes and parses the backward pagination cursor into the specified value type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The value type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns>The decoded <typeparamref name="TKey"/> value, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static TKey? DecodeBefore<TKey>(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
        where TKey : struct
    {
        return Decode<TKey>(parameters.Before, cursorEncoder, decoderRegistry);
    }

    /// <summary>
    /// Asynchronously decodes and parses the forward pagination cursor into the specified value type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The value type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded <typeparamref name="TKey"/> value, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static async ValueTask<TKey?> DecodeAfterAsync<TKey>(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
        where TKey : struct
    {
        if (string.IsNullOrWhiteSpace(parameters.After)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var decoded = await encoder.DecodeAsync(parameters.After, cancellationToken).ConfigureAwait(false);
        return ParseDecodedValue<TKey>(parameters.After, decoded, decoderRegistry);
    }

    /// <summary>
    /// Asynchronously decodes and parses the backward pagination cursor into the specified value type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The value type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded <typeparamref name="TKey"/> value, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static async ValueTask<TKey?> DecodeBeforeAsync<TKey>(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
        where TKey : struct
    {
        if (string.IsNullOrWhiteSpace(parameters.Before)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var decoded = await encoder.DecodeAsync(parameters.Before, cancellationToken).ConfigureAwait(false);
        return ParseDecodedValue<TKey>(parameters.Before, decoded, decoderRegistry);
    }

    /// <summary>
    /// Decodes the forward pagination cursor into a plain string representation.
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <returns>The decoded cursor string, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace or decodes to <see langword="null"/>.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, or tampered with.</exception>
    public static string? DecodeAfterString(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null)
    {
        if (string.IsNullOrWhiteSpace(parameters.After)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        return encoder.Decode(parameters.After);
    }

    /// <summary>
    /// Decodes the backward pagination cursor into a plain string representation.
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <returns>The decoded cursor string, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace or decodes to <see langword="null"/>.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, or tampered with.</exception>
    public static string? DecodeBeforeString(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null)
    {
        if (string.IsNullOrWhiteSpace(parameters.Before)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        return encoder.Decode(parameters.Before);
    }

    /// <summary>
    /// Asynchronously decodes the forward pagination cursor into a plain string representation.
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded cursor string, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace or decodes to <see langword="null"/>.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, or tampered with.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static ValueTask<string?> DecodeAfterStringAsync(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(parameters.After)) return new ValueTask<string?>((string?)null);
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        return encoder.DecodeAsync(parameters.After, cancellationToken);
    }

    /// <summary>
    /// Asynchronously decodes the backward pagination cursor into a plain string representation.
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded cursor string, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace or decodes to <see langword="null"/>.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, or tampered with.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static ValueTask<string?> DecodeBeforeStringAsync(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(parameters.Before)) return new ValueTask<string?>((string?)null);
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        return encoder.DecodeAsync(parameters.Before, cancellationToken);
    }

    /// <summary>
    /// Decodes and parses the forward pagination cursor into the specified reference type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The reference type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns>The decoded <typeparamref name="TKey"/> instance, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static TKey? DecodeAfterReference<TKey>(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
        where TKey : class
    {
        return DecodeReference<TKey>(parameters.After, cursorEncoder, decoderRegistry);
    }

    /// <summary>
    /// Decodes and parses the backward pagination cursor into the specified reference type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The reference type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns>The decoded <typeparamref name="TKey"/> instance, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static TKey? DecodeBeforeReference<TKey>(this CursorPaginationParameters parameters, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
        where TKey : class
    {
        return DecodeReference<TKey>(parameters.Before, cursorEncoder, decoderRegistry);
    }

    /// <summary>
    /// Asynchronously decodes and parses the forward pagination cursor into the specified reference type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The reference type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded <typeparamref name="TKey"/> instance, or <see langword="null"/> if <see cref="CursorPaginationParameters.After"/> is null or whitespace.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static async ValueTask<TKey?> DecodeAfterReferenceAsync<TKey>(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
        where TKey : class
    {
        if (string.IsNullOrWhiteSpace(parameters.After)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var decoded = await encoder.DecodeAsync(parameters.After, cancellationToken).ConfigureAwait(false);
        return ParseDecodedValue<TKey>(parameters.After, decoded, decoderRegistry);
    }

    /// <summary>
    /// Asynchronously decodes and parses the backward pagination cursor into the specified reference type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The reference type of the cursor key.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous decoding.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the decoded <typeparamref name="TKey"/> instance, or <see langword="null"/> if <see cref="CursorPaginationParameters.Before"/> is null or whitespace.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static async ValueTask<TKey?> DecodeBeforeReferenceAsync<TKey>(
        this CursorPaginationParameters parameters,
        ICursorEncoder? cursorEncoder = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
        where TKey : class
    {
        if (string.IsNullOrWhiteSpace(parameters.Before)) return null;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var decoded = await encoder.DecodeAsync(parameters.Before, cancellationToken).ConfigureAwait(false);
        return ParseDecodedValue<TKey>(parameters.Before, decoded, decoderRegistry);
    }

    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    private static TKey? DecodeReference<TKey>(string? opaqueCursor, ICursorEncoder? cursorEncoder, ICursorDecoderRegistry? decoderRegistry) where TKey : class
    {
        if (TryDecode<TKey>(opaqueCursor, out var value, cursorEncoder, decoderRegistry))
        {
            return value;
        }
        return null;
    }

    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    private static TKey? Decode<TKey>(string? opaqueCursor, ICursorEncoder? cursorEncoder, ICursorDecoderRegistry? decoderRegistry) where TKey : struct
    {
        if (TryDecode<TKey>(opaqueCursor, out var value, cursorEncoder, decoderRegistry))
        {
            return value;
        }
        return null;
    }

    /// <summary>
    /// Attempts to decode and parse the forward pagination cursor into the specified key type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The cursor key type to parse.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the forward cursor.</param>
    /// <param name="value">When this method returns, contains the parsed cursor key if decoding succeeded; otherwise, <see langword="default"/>.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns><see langword="true"/> if <see cref="CursorPaginationParameters.After"/> was present and decoded; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is present but malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static bool TryDecodeAfter<TKey>(this CursorPaginationParameters parameters, [NotNullWhen(true)] out TKey? value, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
    {
        return TryDecode<TKey>(parameters.After, out value, cursorEncoder, decoderRegistry);
    }

    /// <summary>
    /// Attempts to decode and parse the backward pagination cursor into the specified key type.
    /// </summary>
    /// <remarks>
    /// When no matching entry is registered in <paramref name="decoderRegistry"/>, this method falls back to
    /// <see cref="Convert.ChangeType(object?, Type, IFormatProvider?)"/> for unsupported types, which is incompatible with
    /// Native AOT and trimming. Register a typed decoder via <see cref="ICursorDecoderRegistry"/> or use the source generator.
    /// </remarks>
    /// <typeparam name="TKey">The cursor key type to parse.</typeparam>
    /// <param name="parameters">The cursor pagination parameters containing the backward cursor.</param>
    /// <param name="value">When this method returns, contains the parsed cursor key if decoding succeeded; otherwise, <see langword="default"/>.</param>
    /// <param name="cursorEncoder">The encoder used to decode the opaque cursor, or <see langword="null"/> to use <see cref="HmacCursorEncoder.DevelopmentDefault"/>.</param>
    /// <param name="decoderRegistry">An optional registry of AOT-safe decoders for custom key types.</param>
    /// <returns><see langword="true"/> if <see cref="CursorPaginationParameters.Before"/> was present and decoded; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor is present but malformed, expired, replayed, or cannot be parsed as <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    public static bool TryDecodeBefore<TKey>(this CursorPaginationParameters parameters, [NotNullWhen(true)] out TKey? value, ICursorEncoder? cursorEncoder = null, ICursorDecoderRegistry? decoderRegistry = null)
    {
        return TryDecode<TKey>(parameters.Before, out value, cursorEncoder, decoderRegistry);
    }

    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    private static bool TryDecode<TKey>(string? opaqueCursor, [NotNullWhen(true)] out TKey? value, ICursorEncoder? cursorEncoder, ICursorDecoderRegistry? decoderRegistry)
    {
        if (string.IsNullOrWhiteSpace(opaqueCursor))
        {
            value = default;
            return false;
        }

        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        var decoded = encoder.Decode(opaqueCursor);
        var parsed = ParseDecodedValue<TKey>(opaqueCursor, decoded, decoderRegistry);
        value = parsed;
        return true;
    }

    [RequiresUnreferencedCode("This method uses Convert.ChangeType as a fallback, which is incompatible with AOT. Use the source generator to register decoders.")]
    [return: NotNull]
    private static TKey ParseDecodedValue<TKey>(string opaqueCursor, string? decoded, ICursorDecoderRegistry? decoderRegistry)
    {
        if (string.IsNullOrEmpty(decoded))
        {
            throw new InvalidPaginationCursorException("Decoded cursor is empty.", opaqueCursor);
        }

        if (decoded.StartsWith("M|", StringComparison.Ordinal))
        {
            throw new InvalidPaginationCursorException("Cursor format is invalid. Expected a single-column keyset cursor, but received a multi-column cursor.", opaqueCursor);
        }

        if (decoded.StartsWith("S|", StringComparison.Ordinal))
        {
            decoded = decoded.Substring(2);
        }

        try
        {
            if (decoderRegistry is not null && decoderRegistry.TryGetDecoder<TKey>(out var decoder) && decoder is not null)
            {
                var customDecoded = decoder(decoded);
                if (customDecoded is null)
                {
                    throw new InvalidPaginationCursorException($"Custom decoder for {typeof(TKey).Name} returned null.", opaqueCursor);
                }
                return customDecoded;
            }

            if (typeof(TKey) == typeof(float))
            {
                float f = float.Parse(decoded, NumberStyles.Float, CultureInfo.InvariantCulture);
                return Unsafe.As<float, TKey>(ref f)!;
            }

            if (typeof(TKey) == typeof(double))
            {
                double dbl = double.Parse(decoded, NumberStyles.Float, CultureInfo.InvariantCulture);
                return Unsafe.As<double, TKey>(ref dbl)!;
            }

            if (typeof(TKey) == typeof(Guid) && Guid.TryParse(decoded, out var g))
            {
                return Unsafe.As<Guid, TKey>(ref g)!;
            }

            if (typeof(TKey) == typeof(DateTime) && DateTime.TryParse(decoded, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            {
                return Unsafe.As<DateTime, TKey>(ref dt)!;
            }

            if (typeof(TKey) == typeof(DateTimeOffset) && DateTimeOffset.TryParse(decoded, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                return Unsafe.As<DateTimeOffset, TKey>(ref dto)!;
            }

            if (typeof(TKey) == typeof(TimeSpan) && TimeSpan.TryParse(decoded, CultureInfo.InvariantCulture, out var ts))
            {
                return Unsafe.As<TimeSpan, TKey>(ref ts)!;
            }

            if (typeof(TKey) == typeof(DateOnly) && DateOnly.TryParse(decoded, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
            {
                return Unsafe.As<DateOnly, TKey>(ref dateOnly)!;
            }

            if (typeof(TKey) == typeof(TimeOnly) && TimeOnly.TryParse(decoded, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timeOnly))
            {
                return Unsafe.As<TimeOnly, TKey>(ref timeOnly)!;
            }

            if (typeof(TKey).IsEnum)
            {
                if (Enum.TryParse(typeof(TKey), decoded, ignoreCase: true, out var enumVal) &&
                    Internal.ValueCoercer.IsValidEnumValue(typeof(TKey), enumVal))
                {
                    return (TKey)enumVal;
                }
                throw new FormatException($"Value '{decoded}' is not a valid {typeof(TKey).Name} enum member.");
            }

            return (TKey)Convert.ChangeType(decoded, typeof(TKey), CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not InvalidPaginationCursorException)
        {
            throw new InvalidPaginationCursorException($"Failed to parse decoded cursor '{decoded}' to type {typeof(TKey).Name}.", opaqueCursor, ex);
        }
    }
}
