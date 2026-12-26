// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

[ApiController]
public sealed class Gate2Challenger2ProbeController : ControllerBase
{
    [HttpGet("/mvc/offset")]
    public IActionResult Offset([FromQuery] PaginationParameters p) =>
        Ok(new { p.Page, p.PageSize });

    [HttpGet("/mvc/cursor")]
    public IActionResult Cursor([FromQuery] CursorPaginationParameters p) =>
        Ok(new { p.First, p.Last, p.After, p.Before });
}

public sealed class Gate2Challenger2MinimalApiRegressionTests
{
    [Fact]
    public async Task MinimalApi_AsParameters_WithAddPaginationValidation_MatchesMvcSymmetry()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(Gate2Challenger2ProbeController).Assembly)
            .AddControllersAsServices();
        builder.Services.AddProblemDetails();
        builder.Services.AddPagination(core =>
        {
            core.DefaultPageSize = 25;
            core.MaxPageSize = 50;
            core.Cursor.Encoder = new HmacCursorEncoder("0123456789abcdef0123456789abcdef");
        });

        await using var app = builder.Build();
        app.MapControllers();
        var group = app.MapGroup("/min").AddPaginationValidation();
        group.MapGet("/offset", ([AsParameters] PaginationParameters p) => Results.Ok(new { p.Page, p.PageSize }));
        group.MapGet("/cursor", ([AsParameters] CursorPaginationParameters p) => Results.Ok(new { p.First, p.Last, p.After, p.Before }));

        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // Omitted query params should use DefaultPageSize = 25 on both MVC and Minimal API (not HTTP 500)
        var mvcDefault = await client.GetAsync("/mvc/offset");
        var minDefault = await client.GetAsync("/min/offset");
        mvcDefault.StatusCode.Should().Be(HttpStatusCode.OK);
        minDefault.StatusCode.Should().Be(HttpStatusCode.OK);
        (await minDefault.Content.ReadAsStringAsync()).Should().Contain("25");

        // Invalid page format and non-positive page should return 400 BadRequest symmetrically (not HTTP 500)
        (await client.GetAsync("/mvc/offset?page=abc")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/min/offset?page=abc")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/mvc/offset?page=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/min/offset?page=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Mutually exclusive cursor parameters should return 400 BadRequest symmetrically (not HTTP 500)
        (await client.GetAsync("/mvc/cursor?first=5&last=5")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/min/cursor?first=5&last=5")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await app.StopAsync();
    }
}
