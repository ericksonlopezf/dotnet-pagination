// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Abstractions.Tests;

public class CursorEncoderTests
{
    private sealed class SyncOnlyCursorEncoder : ICursorEncoder
    {
        public bool DecodeCalled { get; private set; }
        public string? LastOpaqueCursor { get; private set; }
        public bool ThrowOnDecode { get; set; }

        public string? Encode(string? rawCursor) =>
            rawCursor is null ? null : "SYNC_" + rawCursor;

        public string? Decode(string? opaqueCursor)
        {
            DecodeCalled = true;
            LastOpaqueCursor = opaqueCursor;

            if (ThrowOnDecode)
            {
                throw new InvalidPaginationCursorException("Invalid cursor.", opaqueCursor);
            }

            if (opaqueCursor is null)
            {
                return null;
            }

            return opaqueCursor.StartsWith("SYNC_", StringComparison.Ordinal)
                ? opaqueCursor["SYNC_".Length..]
                : opaqueCursor;
        }
    }

    [Fact]
    public async Task DecodeAsync_DefaultImplementation_DelegatesToDecodeAndReturnsExpectedValue()
    {
        ICursorEncoder encoder = new SyncOnlyCursorEncoder();
        var opaque = encoder.Encode("cursor-42");

        var decoded = await encoder.DecodeAsync(opaque);

        decoded.Should().Be("cursor-42");
        ((SyncOnlyCursorEncoder)encoder).DecodeCalled.Should().BeTrue();
        ((SyncOnlyCursorEncoder)encoder).LastOpaqueCursor.Should().Be("SYNC_cursor-42");
    }

    [Fact]
    public async Task DecodeAsync_DefaultImplementation_WithNullCursor_ReturnsNull()
    {
        ICursorEncoder encoder = new SyncOnlyCursorEncoder();

        var decoded = await encoder.DecodeAsync(null);

        decoded.Should().BeNull();
        ((SyncOnlyCursorEncoder)encoder).DecodeCalled.Should().BeTrue();
        ((SyncOnlyCursorEncoder)encoder).LastOpaqueCursor.Should().BeNull();
    }

    [Fact]
    public async Task DecodeAsync_DefaultImplementation_WhenCanceled_ThrowsOperationCanceledExceptionWithoutCallingDecode()
    {
        var syncEncoder = new SyncOnlyCursorEncoder();
        ICursorEncoder encoder = syncEncoder;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = async () => await encoder.DecodeAsync("SYNC_cursor-42", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        syncEncoder.DecodeCalled.Should().BeFalse();
    }

    [Fact]
    public async Task DecodeAsync_DefaultImplementation_WhenDecodeThrows_PropagatesException()
    {
        var syncEncoder = new SyncOnlyCursorEncoder { ThrowOnDecode = true };
        ICursorEncoder encoder = syncEncoder;

        Func<Task> act = async () => await encoder.DecodeAsync("bad-cursor", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Invalid cursor.");
        syncEncoder.DecodeCalled.Should().BeTrue();
    }
}
