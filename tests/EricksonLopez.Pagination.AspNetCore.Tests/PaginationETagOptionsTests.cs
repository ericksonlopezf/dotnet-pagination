// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationETagOptionsTests
{
    [Fact]
    public void DefaultValues_AreCorrect()
    {
        var options = new PaginationETagOptions();
        options.CustomETagFactory.Should().BeNull();
        options.CustomCursorETagFactory.Should().BeNull();
    }

    [Fact]
    public void Default_StaticInstance_HasNullFactories()
    {
        var def = PaginationETagOptions.Default;
        def.Should().NotBeNull();
        def.CustomETagFactory.Should().BeNull();
        def.CustomCursorETagFactory.Should().BeNull();
    }

    [Theory]
    [InlineData("custom-tag", "\"custom-tag\"")]
    [InlineData("\"custom-tag\"", "\"custom-tag\"")]
    [InlineData("\"custom-tag", "\"\"custom-tag\"")]
    [InlineData("custom-tag\"", "\"custom-tag\"\"")]
    [InlineData("", "\"\"")]
    public void CustomETagFactory_InvokedByApplyETagHeaders_ProducesNormalizedETag(string rawReturn, string expectedETag)
    {
        var response = new PagedResponse<string>
        {
            Page = 1,
            PageSize = 10,
            TotalCount = 5,
            Items = new[] { "item1" }
        };
        var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var etagOptions = new PaginationETagOptions
        {
            CustomETagFactory = _ => rawReturn
        };

        bool isNotModified = response.ApplyETagHeaders(httpContext, etagOptions: etagOptions);

        isNotModified.Should().BeFalse();
        httpContext.Response.Headers.ETag.ToString().Should().Be(expectedETag);
    }

    [Fact]
    public void CustomCursorETagFactory_InvokedByApplyETagHeaders_ProducesNormalizedETag()
    {
        var response = new CursorPagedResponse<string>
        {
            PageInfo = new RelayPageInfo { StartCursor = "c1", EndCursor = "c2" },
            Edges = new[] { new Edge<string> { Node = "item1", Cursor = "c1" } }
        };
        var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var etagOptions = new PaginationETagOptions
        {
            CustomCursorETagFactory = _ => "custom-cursor-etag-val"
        };

        response.ApplyETagHeaders(httpContext, etagOptions: etagOptions);

        httpContext.Response.Headers.ETag.ToString().Should().Be("\"custom-cursor-etag-val\"");
    }
}


