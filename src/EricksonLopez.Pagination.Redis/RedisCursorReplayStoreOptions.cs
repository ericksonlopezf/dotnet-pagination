// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Pagination.Redis;

/// <summary>
/// Provides configuration options for <see cref="RedisCursorReplayStore"/>.
/// </summary>
public sealed class RedisCursorReplayStoreOptions
{
    /// <summary>
    /// Specifies the maximum permitted length for <see cref="KeyPrefix"/>.
    /// </summary>
    public const int MaxKeyPrefixLength = 256;

    /// <summary>
    /// Gets or sets the key prefix used when storing nonce keys in Redis.
    /// </summary>
    /// <value>
    /// A non-empty key prefix string of at most <see cref="MaxKeyPrefixLength"/> (256) characters containing no control characters.
    /// The default value is <c>"pagination:replay:"</c>.
    /// </value>
    public string KeyPrefix { get; set; } = "pagination:replay:";

    /// <summary>
    /// Gets or sets the specific Redis database index to use, or <see langword="null"/> to use the default database.
    /// </summary>
    /// <value>A non-negative Redis database index, or <see langword="null"/>. The default value is <see langword="null"/>.</value>
    public int? DatabaseIndex { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the store fails open (permits cursor use) when Redis throws
    /// a connection or timeout error.
    /// </summary>
    /// <value><see langword="true"/> to fail open on connection/timeout errors; otherwise, <see langword="false"/> (fail-closed). The default value is <see langword="false"/>.</value>
    public bool AllowFailOpenOnConnectionError { get; set; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(KeyPrefix))
        {
            throw new ArgumentException("KeyPrefix cannot be null, empty, or whitespace.", nameof(KeyPrefix));
        }

        if (KeyPrefix.Length > MaxKeyPrefixLength)
        {
            throw new ArgumentException($"KeyPrefix cannot exceed {MaxKeyPrefixLength} characters.", nameof(KeyPrefix));
        }

        for (int i = 0; i < KeyPrefix.Length; i++)
        {
            if (char.IsControl(KeyPrefix[i]))
            {
                throw new ArgumentException("KeyPrefix cannot contain control characters.", nameof(KeyPrefix));
            }
        }

        if (DatabaseIndex.HasValue && DatabaseIndex.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(DatabaseIndex), DatabaseIndex.Value, "DatabaseIndex cannot be negative.");
        }
    }
}
