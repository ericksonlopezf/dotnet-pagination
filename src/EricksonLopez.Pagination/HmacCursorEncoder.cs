// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Pagination;

/// <summary>
/// Provides HMAC-SHA256 signing and verification of cursor values to prevent tampering.
/// </summary>
/// <remarks>
/// <para>
/// DI Lifetime: When registered as a Singleton in dependency injection,
/// the container automatically manages its lifetime and invokes <see cref="Dispose()"/> during shutdown.
/// </para>
/// </remarks>
public sealed class HmacCursorEncoder : ICursorEncoder, IDisposable
{
    private const byte FrameVersion = 0x03;
    private const byte FlagHasExpiry = 0x01;
    private const byte FlagHasTenant = 0x02;
    private const byte FlagHasNonce = 0x04;
    private const byte AllowedFlagsMask = FlagHasExpiry | FlagHasTenant | FlagHasNonce;

    private const int DisposedFlag = unchecked((int)0x8000_0000);
    private const int MaxCursorInputLength = 8192;
    private const string TamperedErrorReason = "tampered";
    private const string UnrecognizedCursorMessage = "The cursor format is unrecognized or has been tampered with.";

    private static readonly long MinUnixTimeSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long MaxUnixTimeSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private byte[]? _key;
    private int _state;

    private readonly ICursorEncoder _innerEncoder;
    private readonly TimeSpan? _ttl;
    private readonly TimeSpan _clockSkewTolerance;
    private readonly ICursorReplayStore? _replayStore;
    private readonly TimeSpan _nonceTtl;
    private readonly ILogger? _logger;
    private readonly Func<string?>? _tenantContextProvider;

    /// <summary>
    /// Gets a value indicating whether this instance uses the built-in development fallback key.
    /// </summary>
    public bool IsDevelopmentDefault { get; }

    /// <summary>
    /// Gets a fallback HMAC encoder instance configured with a development key.
    /// This instance is immune to <see cref="Dispose()"/> and MUST NOT be used in production.
    /// </summary>
    public static HmacCursorEncoder DevelopmentDefault { get; } =
        new HmacCursorEncoder("EricksonLopez.Pagination.DevelopmentKey.Fallback.DoNotUseInProduction", isDevelopmentDefault: true);

    /// <summary>
    /// Initializes a new instance of the <see cref="HmacCursorEncoder"/> class with the specified UTF-8 string secret key and optional security settings.
    /// </summary>
    /// <param name="secretKey">The secret key used for HMAC-SHA256 signing. Must be at least 32 bytes after UTF-8 encoding.</param>
    /// <param name="innerEncoder">The underlying encoder used to format the signed payload. Defaults to <see cref="Base64CursorEncoder.Default"/>.</param>
    /// <param name="timeToLive">An optional time-to-live duration for cursor expiration.</param>
    /// <param name="clockSkewTolerance">An optional tolerance for clock skew in distributed environments. Defaults to 30 seconds.</param>
    /// <param name="replayStore">An optional replay store for single-use cursor validation.</param>
    /// <param name="logger">An optional logger for cursor security and expiration events.</param>
    /// <param name="tenantContextProvider">An optional provider for current tenant context to scope cursors to tenants.</param>
    /// <exception cref="ArgumentNullException"><paramref name="secretKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="secretKey"/> is shorter than 32 bytes after UTF-8 encoding.</exception>
    public HmacCursorEncoder(
        string secretKey,
        ICursorEncoder? innerEncoder = null,
        TimeSpan? timeToLive = null,
        TimeSpan? clockSkewTolerance = null,
        ICursorReplayStore? replayStore = null,
        ILogger? logger = null,
        Func<string?>? tenantContextProvider = null)
        : this(
            GetValidatedUtf8Key(secretKey),
            innerEncoder,
            timeToLive,
            clockSkewTolerance,
            replayStore,
            logger,
            tenantContextProvider,
            isDevelopmentDefault: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HmacCursorEncoder"/> class with the specified raw byte array secret key.
    /// </summary>
    /// <param name="secretKey">The secret key bytes used for HMAC-SHA256 signing. Must be at least 32 bytes (256 bits). A defensive copy is retained.</param>
    /// <param name="innerEncoder">The underlying encoder used to format the signed payload. Defaults to <see cref="Base64CursorEncoder.Default"/>.</param>
    /// <param name="timeToLive">An optional time-to-live duration for cursor expiration.</param>
    /// <param name="clockSkewTolerance">An optional tolerance for clock skew in distributed environments. Defaults to 30 seconds.</param>
    /// <param name="replayStore">An optional replay store for single-use cursor validation.</param>
    /// <param name="logger">An optional logger for cursor security and expiration events.</param>
    /// <param name="tenantContextProvider">An optional provider for current tenant context to scope cursors to tenants.</param>
    /// <exception cref="ArgumentNullException"><paramref name="secretKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="secretKey"/> is shorter than 32 bytes.</exception>
    public HmacCursorEncoder(
        byte[] secretKey,
        ICursorEncoder? innerEncoder = null,
        TimeSpan? timeToLive = null,
        TimeSpan? clockSkewTolerance = null,
        ICursorReplayStore? replayStore = null,
        ILogger? logger = null,
        Func<string?>? tenantContextProvider = null)
        : this(
            CloneValidatedByteArrayKey(secretKey),
            innerEncoder,
            timeToLive,
            clockSkewTolerance,
            replayStore,
            logger,
            tenantContextProvider,
            isDevelopmentDefault: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HmacCursorEncoder"/> class with the specified read-only byte span secret key.
    /// </summary>
    /// <param name="secretKey">The secret key bytes used for HMAC-SHA256 signing. Must be at least 32 bytes (256 bits). A defensive copy is retained.</param>
    /// <param name="innerEncoder">The underlying encoder used to format the signed payload. Defaults to <see cref="Base64CursorEncoder.Default"/>.</param>
    /// <param name="timeToLive">An optional time-to-live duration for cursor expiration.</param>
    /// <param name="clockSkewTolerance">An optional tolerance for clock skew in distributed environments. Defaults to 30 seconds.</param>
    /// <param name="replayStore">An optional replay store for single-use cursor validation.</param>
    /// <param name="logger">An optional logger for cursor security and expiration events.</param>
    /// <param name="tenantContextProvider">An optional provider for current tenant context to scope cursors to tenants.</param>
    /// <exception cref="ArgumentException"><paramref name="secretKey"/> is shorter than 32 bytes.</exception>
    public HmacCursorEncoder(
        ReadOnlySpan<byte> secretKey,
        ICursorEncoder? innerEncoder = null,
        TimeSpan? timeToLive = null,
        TimeSpan? clockSkewTolerance = null,
        ICursorReplayStore? replayStore = null,
        ILogger? logger = null,
        Func<string?>? tenantContextProvider = null)
        : this(
            ValidateSpanKey(secretKey),
            innerEncoder,
            timeToLive,
            clockSkewTolerance,
            replayStore,
            logger,
            tenantContextProvider,
            isDevelopmentDefault: false)
    {
    }

    private HmacCursorEncoder(string secretKey, bool isDevelopmentDefault)
        : this(
            GetValidatedUtf8Key(secretKey),
            innerEncoder: null,
            timeToLive: null,
            clockSkewTolerance: null,
            replayStore: null,
            logger: null,
            tenantContextProvider: null,
            isDevelopmentDefault: isDevelopmentDefault)
    {
    }

    private HmacCursorEncoder(
        byte[] key,
        ICursorEncoder? innerEncoder,
        TimeSpan? timeToLive,
        TimeSpan? clockSkewTolerance,
        ICursorReplayStore? replayStore,
        ILogger? logger,
        Func<string?>? tenantContextProvider,
        bool isDevelopmentDefault)
    {
        _key = key;
        _innerEncoder = innerEncoder ?? Base64CursorEncoder.Default;
        _ttl = timeToLive;
        _clockSkewTolerance = clockSkewTolerance ?? TimeSpan.FromSeconds(30);
        _replayStore = replayStore;
        _nonceTtl = timeToLive ?? TimeSpan.FromHours(1);
        _logger = logger;
        _tenantContextProvider = tenantContextProvider;
        IsDevelopmentDefault = isDevelopmentDefault;
    }

    private static byte[] GetValidatedUtf8Key(string secretKey)
    {
        ArgumentNullException.ThrowIfNull(secretKey);
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        if (keyBytes.Length < 32)
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            throw new ArgumentException("Secret key must be at least 32 bytes (256 bits) long after UTF-8 encoding for secure HMAC signing.", nameof(secretKey));
        }
        return keyBytes;
    }

    private static byte[] CloneValidatedByteArrayKey(byte[] secretKey)
    {
        ArgumentNullException.ThrowIfNull(secretKey);
        if (secretKey.Length < 32)
        {
            throw new ArgumentException("Secret key must be at least 32 bytes (256 bits) long for secure HMAC signing.", nameof(secretKey));
        }
        return (byte[])secretKey.Clone();
    }

    private static byte[] ValidateSpanKey(ReadOnlySpan<byte> secretKey)
    {
        if (secretKey.Length < 32)
        {
            throw new ArgumentException("Secret key must be at least 32 bytes (256 bits) long for secure HMAC signing.", nameof(secretKey));
        }
        return secretKey.ToArray();
    }

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    public string? Encode(string? rawCursor)
    {
        EnsureNotDisposed();
        if (string.IsNullOrWhiteSpace(rawCursor)) return rawCursor;

        var tenant = _tenantContextProvider?.Invoke();
        bool hasTenant = !string.IsNullOrEmpty(tenant);
        bool hasExpiry = _ttl.HasValue;
        bool hasNonce = _replayStore is not null;

        byte flags = 0;
        if (hasExpiry) flags |= FlagHasExpiry;
        if (hasTenant) flags |= FlagHasTenant;
        if (hasNonce) flags |= FlagHasNonce;

        int tenantMaxBytes = hasTenant ? Encoding.UTF8.GetMaxByteCount(tenant!.Length) : 0;
        int cursorMaxBytes = Encoding.UTF8.GetMaxByteCount(rawCursor.Length);
        int maxFrameBytes = 2 + (hasExpiry ? 8 : 0) + (hasTenant ? 4 + tenantMaxBytes : 0) + (hasNonce ? 16 : 0) + 4 + cursorMaxBytes;

        byte[]? rentedFrame = null;
        Span<byte> frameBuffer = maxFrameBytes <= 1024
            ? stackalloc byte[maxFrameBytes]
            : (rentedFrame = ArrayPool<byte>.Shared.Rent(maxFrameBytes));

        try
        {
            int offset = 0;
            frameBuffer[offset++] = FrameVersion;
            frameBuffer[offset++] = flags;

            if (hasExpiry)
            {
                long expiresAt = DateTimeOffset.UtcNow.Add(_ttl!.Value).ToUnixTimeSeconds();
                BinaryPrimitives.WriteInt64LittleEndian(frameBuffer.Slice(offset, 8), expiresAt);
                offset += 8;
            }

            if (hasTenant)
            {
                int tenantLenOffset = offset;
                offset += 4;
                int tenantBytesWritten = Encoding.UTF8.GetBytes(tenant!, frameBuffer.Slice(offset));
                BinaryPrimitives.WriteInt32LittleEndian(frameBuffer.Slice(tenantLenOffset, 4), tenantBytesWritten);
                offset += tenantBytesWritten;
            }

            if (hasNonce)
            {
                Guid.NewGuid().TryWriteBytes(frameBuffer.Slice(offset, 16));
                offset += 16;
            }

            int cursorLenOffset = offset;
            offset += 4;
            int cursorBytesWritten = Encoding.UTF8.GetBytes(rawCursor, frameBuffer.Slice(offset));
            BinaryPrimitives.WriteInt32LittleEndian(frameBuffer.Slice(cursorLenOffset, 4), cursorBytesWritten);
            offset += cursorBytesWritten;

            var actualFrame = frameBuffer.Slice(0, offset);

            Span<byte> hash = stackalloc byte[32];
            SignFrameBytes(actualFrame, hash);

            var frameBase64Url = EncodeBase64Url(actualFrame);
            var tagBase64Url = EncodeBase64Url(hash);
            var payload = $"{frameBase64Url}.{tagBase64Url}";

            return _innerEncoder.Encode(payload);
        }
        finally
        {
            if (rentedFrame is not null)
            {
                CryptographicOperations.ZeroMemory(rentedFrame.AsSpan(0, maxFrameBytes));
                ArrayPool<byte>.Shared.Return(rentedFrame);
            }
            else
            {
                CryptographicOperations.ZeroMemory(frameBuffer);
            }
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    /// <exception cref="InvalidPaginationCursorException">The cursor signature is invalid, missing a nonce, or tampering was detected.</exception>
    /// <exception cref="ExpiredPaginationCursorException">The cursor has expired according to its time-to-live.</exception>
    /// <exception cref="ReplayedPaginationCursorException">The cursor has already been consumed and replay was detected.</exception>
    public string? Decode(string? opaqueCursor)
    {
        EnsureNotDisposed();
        if (string.IsNullOrWhiteSpace(opaqueCursor)) return opaqueCursor;

        ValidateInputLength(opaqueCursor);

        var payload = _innerEncoder.Decode(opaqueCursor);
        if (payload is null) return null;

        var rawCursor = VerifyAndParsePayload(payload, opaqueCursor, out var extractedNonce);

        if (_replayStore is not null && !_replayStore.TryAcquireNonce(extractedNonce!, _nonceTtl))
        {
            PaginationMetrics.RecordCursorError("replayed");
            PaginationLogEvents.LogCursorReplayed(_logger, opaqueCursor, extractedNonce);
            throw new ReplayedPaginationCursorException("The pagination cursor has already been consumed (replay attack detected).", opaqueCursor, extractedNonce);
        }

        return rawCursor;
    }

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
    /// <exception cref="InvalidPaginationCursorException">The cursor signature is invalid, missing a nonce, or tampering was detected.</exception>
    /// <exception cref="ExpiredPaginationCursorException">The cursor has expired according to its time-to-live.</exception>
    /// <exception cref="ReplayedPaginationCursorException">The cursor has already been consumed and replay was detected.</exception>
    public async ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(opaqueCursor)) return opaqueCursor;

        ValidateInputLength(opaqueCursor);

        var payload = await _innerEncoder.DecodeAsync(opaqueCursor, cancellationToken).ConfigureAwait(false);
        if (payload is null) return null;

        var rawCursor = VerifyAndParsePayload(payload, opaqueCursor, out var extractedNonce);

        if (_replayStore is not null)
        {
            bool acquired = await _replayStore.TryAcquireNonceAsync(extractedNonce!, _nonceTtl, cancellationToken).ConfigureAwait(false);
            if (!acquired)
            {
                PaginationMetrics.RecordCursorError("replayed");
                PaginationLogEvents.LogCursorReplayed(_logger, opaqueCursor, extractedNonce);
                throw new ReplayedPaginationCursorException("The pagination cursor has already been consumed (replay attack detected).", opaqueCursor, extractedNonce);
            }
        }

        return rawCursor;
    }

    private void ValidateInputLength(string opaqueCursor)
    {
        if (opaqueCursor.Length > MaxCursorInputLength)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            var preview = string.Concat(opaqueCursor.AsSpan(0, 256), "...");
            throw new InvalidPaginationCursorException(
                $"The cursor exceeds the maximum allowed length of {MaxCursorInputLength} characters.",
                preview);
        }
    }

    private string VerifyAndParsePayload(string payload, string opaqueCursor, out string? extractedNonce)
    {
        int dotIndex = payload.IndexOf('.');
        if (dotIndex <= 0 || payload.LastIndexOf('.') != dotIndex)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException("The cursor is not signed correctly.", opaqueCursor);
        }

        var framePart = payload.AsSpan(0, dotIndex);
        var sigPart = payload.AsSpan(dotIndex + 1);

        Span<byte> providedTag = stackalloc byte[32];
        bool isValidSigFormat = TryDecodeBase64Url(sigPart, providedTag, out int sigBytesWritten) && sigBytesWritten == 32;

        int maxFrameBytes = GetMaxBase64UrlDecodedLength(framePart.Length);
        byte[]? rentedFrame = null;
        Span<byte> frameBuffer = maxFrameBytes <= 1024
            ? stackalloc byte[maxFrameBytes]
            : (rentedFrame = ArrayPool<byte>.Shared.Rent(maxFrameBytes));

        try
        {
            bool isValidFrameFormat = TryDecodeBase64Url(framePart, frameBuffer, out int frameBytesWritten);
            var actualFrame = isValidFrameFormat ? frameBuffer.Slice(0, frameBytesWritten) : ReadOnlySpan<byte>.Empty;

            Span<byte> expectedTag = stackalloc byte[32];
            SignFrameBytes(actualFrame, expectedTag);

            // Constant-time MAC verification MUST execute before parsing any payload fields or accessing replay store.
            bool macMatches = CryptographicOperations.FixedTimeEquals(providedTag, expectedTag);
            if (!isValidSigFormat || !isValidFrameFormat || !macMatches)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException("The cursor signature is invalid. Tampering detected.", opaqueCursor);
            }

            return ParseVerifiedFrame(actualFrame, opaqueCursor, out extractedNonce);
        }
        finally
        {
            if (rentedFrame is not null)
            {
                CryptographicOperations.ZeroMemory(rentedFrame.AsSpan(0, maxFrameBytes));
                ArrayPool<byte>.Shared.Return(rentedFrame);
            }
            else
            {
                CryptographicOperations.ZeroMemory(frameBuffer);
            }
        }
    }

    private string ParseVerifiedFrame(ReadOnlySpan<byte> frame, string opaqueCursor, out string? extractedNonce)
    {
        if (frame.Length < 6 || frame[0] != FrameVersion)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
        }

        byte flags = frame[1];
        if ((flags & ~AllowedFlagsMask) != 0)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
        }

        // Prevent TTL downgrade attacks: if encoder requires TTL, reject tokens signed without an expiry timestamp.
        if (_ttl.HasValue && (flags & FlagHasExpiry) == 0)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
        }

        int offset = 2;

        if ((flags & FlagHasExpiry) != 0)
        {
            if (frame.Length - offset < 8)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
            }

            long expiresAt = BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(offset, 8));
            offset += 8;

            if (expiresAt < MinUnixTimeSeconds || expiresAt > MaxUnixTimeSeconds)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
            }

            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long skewSec = (long)_clockSkewTolerance.TotalSeconds;
            if (nowSec - skewSec > expiresAt)
            {
                var exp = DateTimeOffset.FromUnixTimeSeconds(expiresAt);
                PaginationMetrics.RecordCursorError("expired");
                PaginationLogEvents.LogCursorExpired(_logger, opaqueCursor, exp);
                throw new ExpiredPaginationCursorException(opaqueCursor, exp);
            }
        }

        string? extractedTenant = null;
        if ((flags & FlagHasTenant) != 0)
        {
            if (frame.Length - offset < 4)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
            }

            int tenantLen = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(offset, 4));
            offset += 4;
            if (tenantLen <= 0 || frame.Length - offset < tenantLen)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
            }

            extractedTenant = DecodeUtf8Segment(frame.Slice(offset, tenantLen), opaqueCursor);
            offset += tenantLen;
        }

        extractedNonce = null;
        if ((flags & FlagHasNonce) != 0)
        {
            if (frame.Length - offset < 16)
            {
                PaginationMetrics.RecordCursorError(TamperedErrorReason);
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
            }

            extractedNonce = new Guid(frame.Slice(offset, 16)).ToString("N");
            offset += 16;
        }

        if (frame.Length - offset < 4)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
        }

        int cursorLen = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(offset, 4));
        offset += 4;
        if (cursorLen < 0 || frame.Length - offset != cursorLen)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor);
        }

        string rawCursorStr = DecodeUtf8Segment(frame.Slice(offset, cursorLen), opaqueCursor);

        ValidateTenantContext(extractedTenant, opaqueCursor);

        if (_replayStore is not null && string.IsNullOrEmpty(extractedNonce))
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException("The cursor is missing a required replay protection nonce.", opaqueCursor);
        }

        return rawCursorStr;
    }

    private string DecodeUtf8Segment(ReadOnlySpan<byte> utf8Bytes, string opaqueCursor)
    {
        try
        {
            return StrictUtf8.GetString(utf8Bytes);
        }
        catch (DecoderFallbackException ex)
        {
            PaginationMetrics.RecordCursorError(TamperedErrorReason);
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(UnrecognizedCursorMessage, opaqueCursor, ex);
        }
    }

    private void ValidateTenantContext(string? extractedTenant, string opaqueCursor)
    {
        var currentTenant = _tenantContextProvider?.Invoke();
        if (!string.IsNullOrEmpty(currentTenant))
        {
            if (string.IsNullOrEmpty(extractedTenant))
            {
                PaginationMetrics.RecordCursorError("tenant_mismatch");
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(
                    "The cursor is missing required tenant context.",
                    opaqueCursor);
            }

            if (!string.Equals(extractedTenant, currentTenant, StringComparison.Ordinal))
            {
                PaginationMetrics.RecordCursorError("tenant_mismatch");
                PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
                throw new InvalidPaginationCursorException(
                    "The cursor is invalid for the current tenant context.",
                    opaqueCursor);
            }
        }
        else if (!string.IsNullOrEmpty(extractedTenant))
        {
            PaginationMetrics.RecordCursorError("tenant_mismatch");
            PaginationLogEvents.LogCursorTampered(_logger, opaqueCursor);
            throw new InvalidPaginationCursorException(
                "The cursor is scoped to a specific tenant but no tenant context was provided.",
                opaqueCursor);
        }
    }

    private void EnsureNotDisposed()
    {
        ObjectDisposedException.ThrowIf((Volatile.Read(ref _state) & DisposedFlag) != 0, this);
    }

    private void SignFrameBytes(ReadOnlySpan<byte> frameBytes, Span<byte> destinationHash)
    {
        byte[] key = AcquireKeyLease();
        try
        {
            HMACSHA256.TryHashData(key.AsSpan(), frameBytes, destinationHash, out _);
        }
        finally
        {
            Interlocked.Decrement(ref _state);
        }
    }

    private byte[] AcquireKeyLease()
    {
        while (true)
        {
            int state = Volatile.Read(ref _state);
            ObjectDisposedException.ThrowIf((state & DisposedFlag) != 0, this);

            if (Interlocked.CompareExchange(ref _state, state + 1, state) == state)
            {
                return Volatile.Read(ref _key)!;
            }
        }
    }

    private static string EncodeBase64Url(ReadOnlySpan<byte> data)
    {
        return Base64Url.EncodeToString(data);
    }

    private static int GetMaxBase64UrlDecodedLength(int charLength)
    {
        return Base64Url.GetMaxDecodedLength(charLength);
    }

    private static bool TryDecodeBase64Url(ReadOnlySpan<char> chars, Span<byte> destination, out int bytesWritten)
    {
        var status = Base64Url.DecodeFromChars(chars, destination, out _, out bytesWritten);
        return status == OperationStatus.Done;
    }

    /// <summary>
    /// Zeroes and releases the sensitive key material held by this <see cref="HmacCursorEncoder"/> instance.
    /// </summary>
    /// <remarks>
    /// Calling this method multiple times is safe and idempotent. Does nothing on <see cref="DevelopmentDefault"/>.
    /// </remarks>
    public void Dispose()
    {
        if (IsDevelopmentDefault) return;

        int previousState = Interlocked.Or(ref _state, DisposedFlag);
        if ((previousState & DisposedFlag) != 0) return;

        var spin = default(SpinWait);
        while ((Volatile.Read(ref _state) & ~DisposedFlag) != 0)
        {
            spin.SpinOnce();
        }

        var key = Interlocked.Exchange(ref _key, null);
        if (key is not null)
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
