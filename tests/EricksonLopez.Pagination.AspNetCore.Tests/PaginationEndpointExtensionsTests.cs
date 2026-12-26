// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationEndpointExtensionsTests
{
    [Fact]
    public void AddPaginationValidation_NullBuilders_ThrowArgumentNullException()
    {
        RouteHandlerBuilder nullHandler = null!;
        RouteGroupBuilder nullGroup = null!;

        Action actHandler = () => nullHandler.AddPaginationValidation();
        actHandler.Should().Throw<ArgumentNullException>().WithParameterName("builder");

        Action actGroup = () => nullGroup.AddPaginationValidation();
        actGroup.Should().Throw<ArgumentNullException>().WithParameterName("builder");
    }

    [Fact]
    public void AddPaginationValidation_RouteHandlerBuilder_AddsFilter()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        var routeHandlerBuilder = app.MapGet("/test", () => "test");
        var result = routeHandlerBuilder.AddPaginationValidation();

        result.Should().BeSameAs(routeHandlerBuilder);
    }

    [Fact]
    public void AddPaginationValidation_RouteGroupBuilder_AddsFilter()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        var groupBuilder = app.MapGroup("/group");
        var result = groupBuilder.AddPaginationValidation();

        result.Should().BeSameAs(groupBuilder);
    }

    [Fact]
    public async Task AddPaginationValidation_OnRouteHandler_WithClampPageSizeToMax_ClampsBeyond100kAndRejectsInvalidQuery()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddPagination(
            core =>
            {
                core.DefaultPageSize = 25;
                core.MaxPageSize = 50;
                core.Cursor.Encoder = new HmacCursorEncoder("0123456789abcdef0123456789abcdef");
            },
            asp => asp.ClampPageSizeToMax = true);

        await using var app = builder.Build();
        app.MapGet("/direct/offset", ([AsParameters] PaginationParameters p) => Results.Ok(new { p.Page, p.PageSize }))
            .AddPaginationValidation();
        app.MapGet("/direct/cursor", ([AsParameters] CursorPaginationParameters p) => Results.Ok(new { p.First, p.Last, p.After, p.Before }))
            .AddPaginationValidation();

        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var clampedOffset = await client.GetAsync("/direct/offset?page=2&pageSize=200000");
        clampedOffset.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clampedOffset.Content.ReadAsStringAsync()).Should().Contain("\"page\":2").And.Contain("\"pageSize\":50");

        var clampedFirst = await client.GetAsync("/direct/cursor?first=200000&after=cur1");
        clampedFirst.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clampedFirst.Content.ReadAsStringAsync()).Should().Contain("\"first\":50");

        var clampedLast = await client.GetAsync("/direct/cursor?last=200000&before=cur2");
        clampedLast.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clampedLast.Content.ReadAsStringAsync()).Should().Contain("\"last\":50");

        var omittedPageSize = await client.GetAsync("/direct/offset?page=3");
        omittedPageSize.StatusCode.Should().Be(HttpStatusCode.OK);
        (await omittedPageSize.Content.ReadAsStringAsync()).Should().Contain("\"page\":3").And.Contain("\"pageSize\":25");

        var badPage = await client.GetAsync("/direct/offset?page=abc");
        badPage.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badPage.Content.ReadAsStringAsync()).Should().Contain("page must be a valid integer.");

        await app.StopAsync();
    }

    [Fact]
    public async Task AddPaginationValidation_WithoutAddPaginationAndEmptyQuery_UsesFallbackDefaultsAndValidates()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using var app = builder.Build();
        app.MapGet("/bare", (HttpContext ctx) => Results.Ok(new { HasQuery = ctx.Request.Query.Count > 0 }))
            .AddPaginationValidation();

        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var bare = await client.GetAsync("/bare");
        bare.StatusCode.Should().Be(HttpStatusCode.OK);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("\"hasQuery\":false");

        var tooLarge = await client.GetAsync("/bare?pageSize=1001");
        tooLarge.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooLarge.Content.ReadAsStringAsync()).Should().Contain("pageSize cannot exceed 1000.");

        await app.StopAsync();
    }
}



