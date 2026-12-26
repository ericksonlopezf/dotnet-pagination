// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F03 — Keyset / Cursor Encoding.
/// </summary>
public class F03_CursorEncodingTests
{
    private const string TestKey = "01234567890123456789012345678901"; // 32 bytes

    [Fact]
    public void F03_01_Base64CursorEncoder_EncodesAndDecodesCorrectly()
    {
        var encoder = Base64CursorEncoder.Default;
        string original = "order_id_12345|timestamp_987654";

        var encoded = encoder.Encode(original);
        encoded.Should().NotBeNullOrEmpty();
        encoded.Should().NotBe(original);

        var decoded = encoder.Decode(encoded);
        decoded.Should().Be(original);
    }

    [Fact]
    public void F03_02_HmacCursorEncoder_SignsAndDecodesPayload()
    {
        using var encoder = new HmacCursorEncoder(TestKey);
        string original = "cursor-payload-42";

        var encoded = encoder.Encode(original);
        encoded.Should().NotBeNullOrEmpty();

        var decoded = encoder.Decode(encoded);
        decoded.Should().Be(original);
    }

    [Fact]
    public void F03_03_CursorPaginationParameters_ParsesForwardParameters()
    {
        string raw = "first=15&after=dXNlcl8xMjM=";
        var parameters = CursorPaginationParameters.Parse(raw, null);

        parameters.First.Should().Be(15);
        parameters.After.Should().Be("dXNlcl8xMjM=");
        parameters.Last.Should().BeNull();
        parameters.Before.Should().BeNull();
    }

    [Fact]
    public void F03_04_CursorPaginationParameters_ParsesBackwardParameters()
    {
        string raw = "last=20&before=Y2F0YWxvZ185OTk=";
        var parameters = CursorPaginationParameters.Parse(raw, null);

        parameters.Last.Should().Be(20);
        parameters.Before.Should().Be("Y2F0YWxvZ185OTk=");
        parameters.First.Should().BeNull();
        parameters.After.Should().BeNull();
    }

    [Fact]
    public void F03_05_CursorPagedList_InitializesWithCursorsAndFlags()
    {
        var items = new List<string> { "alpha", "beta", "gamma" };
        var list = CursorPagedList<string>.Create(
            items: items,
            startCursor: "cursor_start",
            endCursor: "cursor_end",
            hasPreviousPage: true,
            hasNextPage: true);

        list.Count.Should().Be(3);
        list.StartCursor.Should().Be("cursor_start");
        list.EndCursor.Should().Be("cursor_end");
        list.HasPreviousPage.Should().BeTrue();
        list.HasNextPage.Should().BeTrue();
    }
}
