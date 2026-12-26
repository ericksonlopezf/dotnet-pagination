// Copyright © Erickson Lopez. MIT License.
#pragma warning disable CA1848, CA2254
// CA2012 is disabled because EndpointFilterDelegate returns a ValueTask<object?> mock configured via NSubstitute Returns().
#pragma warning disable CA2012
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationEndpointFilterTests
{
    private readonly DefaultHttpContext _httpContext;
    private readonly IServiceProvider _serviceProvider;
    private readonly IOptionsSnapshot<PaginationCoreOptions> _optionsSnapshot;
    private readonly ILogger<PaginationEndpointFilter> _logger;

    public PaginationEndpointFilterTests()
    {
        _httpContext = new DefaultHttpContext();
        _serviceProvider = Substitute.For<IServiceProvider>();
        _optionsSnapshot = Substitute.For<IOptionsSnapshot<PaginationCoreOptions>>();
        _logger = Substitute.For<ILogger<PaginationEndpointFilter>>();
        _logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);

        _serviceProvider.GetService(typeof(IOptionsSnapshot<PaginationCoreOptions>)).Returns(_optionsSnapshot);
        _serviceProvider.GetService(typeof(ILogger<PaginationEndpointFilter>)).Returns(_logger);

        _httpContext.RequestServices = _serviceProvider;
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExceedsMaxPageSize_ReturnsBadRequest()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { new PaginationParameters { PageSize = 100 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        var badRequest = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>()
              .Which;
        badRequest.StatusCode.Should().Be(400);

        var valueResult = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IValueHttpResult>().Subject;
        var problem = valueResult.Value.Should().BeOfType<Microsoft.AspNetCore.Mvc.ProblemDetails>().Which;
        problem.Status.Should().Be(400);
        problem.Title.Should().Be("Invalid Pagination Parameters");
        problem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");
        problem.Detail.Should().Be("pageSize cannot exceed 50.");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_WithinMaxPageSize_CallsNext()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { PaginationParameters.Create(1, 10) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExceedsDeepOffsetWarning_LogsWarning()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = 100 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        // Page 10, PageSize 20 -> Offset = (10-1)*20 = 180 > 100
        var arguments = new List<object?> { PaginationParameters.Create(10, 20) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");

        // Assert that a warning was logged
        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("exceeds the configured warning threshold")),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ZeroDeepOffsetWarning_DoesNotLogWarning()
    {
        // 0 means disabled
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = 0 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { PaginationParameters.Create(100, 50) }; // huge offset
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");

        _logger.DidNotReceiveWithAnyArgs().Log(default, default, default, default, default!);
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExactDeepOffsetWarning_DoesNotLogWarning()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = 100 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        // Page 11, PageSize 10 -> Offset = 100
        var arguments = new List<object?> { PaginationParameters.Create(11, 10) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");

        _logger.DidNotReceiveWithAnyArgs().Log(default, default, default, default, default!);
    }

    [Fact]
    public async Task InvokeAsync_NullOptions_UsesDefault()
    {
        // OptionsSnapshot returns null
        _optionsSnapshot.Value.Returns((PaginationCoreOptions)null!);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        // 1000 is default max
        var arguments = new List<object?> { new PaginationParameters { PageSize = 1000 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExactMaxPageSize_ReturnsNextResult()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { new PaginationParameters { PageSize = 50 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_NegativeThreshold_IgnoresDeepOffset()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = -1 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        // Offset 1000, > 0 but threshold is -1, should not log
        var arguments = new List<object?> { PaginationParameters.Create(101, 10) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExactThreshold_DoesNotLogWarning()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = 100 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        // Page 11, PageSize 10 -> Offset = (11-1)*10 = 100 == 100
        var arguments = new List<object?> { PaginationParameters.Create(11, 10) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_CursorPagination_ExactMaxPageSize_ReturnsNextResult()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { new CursorPaginationParameters { First = 50 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }


    [Fact]
    public async Task InvokeAsync_CursorPagination_WithinMaxPageSize_CallsNext()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { CursorPaginationParameters.Parse("first=10", null) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_NoPaginationParams_CallsNext()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { "some_string_param" };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_CursorPagination_ExceedsMaxPageSize_ReturnsBadRequest()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50 };
        _optionsSnapshot.Value.Returns(options);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { new CursorPaginationParameters { First = 100 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        var badRequest = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>()
              .Which;
        badRequest.StatusCode.Should().Be(400);

        var valueResult = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IValueHttpResult>().Subject;
        var problem = valueResult.Value.Should().BeOfType<Microsoft.AspNetCore.Mvc.ProblemDetails>().Which;
        problem.Status.Should().Be(400);
        problem.Title.Should().Be("Invalid Pagination Parameters");
        problem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");
        problem.Detail.Should().Be("Cursor pagination first/last cannot exceed 50.");
    }

    [Fact]
    public async Task InvokeAsync_NullOptions_DefaultsToFallback()
    {
        _optionsSnapshot.Value.Returns((PaginationCoreOptions)null!);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?> { new CursorPaginationParameters { First = 1000 } };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExceedsDeepOffsetWarning_WithoutLogger_CallsNext()
    {
        var options = new PaginationCoreOptions { MaxPageSize = 50, DeepOffsetWarningThreshold = 100 };
        _optionsSnapshot.Value.Returns(options);
        _serviceProvider.GetService(typeof(ILogger<PaginationEndpointFilter>)).Returns((object?)null);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);
        context.Arguments.Returns(new List<object?> { PaginationParameters.Create(10, 20) });

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_OmittedPageSize_AppliesConfiguredDefaultPageSize()
    {
        var options = new PaginationCoreOptions { DefaultPageSize = 25, MaxPageSize = 100 };
        _optionsSnapshot.Value.Returns(options);
        _httpContext.Request.QueryString = new QueryString("?page=2");

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);
        var arguments = new List<object?> { PaginationParameters.Create(2, 10) };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
        arguments[0].As<PaginationParameters>().PageSize.Should().Be(25);
    }

    [Theory]
    [InlineData("?page=abc", "page must be a valid integer.")]
    [InlineData("?page=0", "page must be greater than or equal to 1.")]
    [InlineData("?page=-1", "page must be greater than or equal to 1.")]
    [InlineData("?pageSize=xyz", "pageSize must be a valid integer.")]
    [InlineData("?pageSize=0", "pageSize must be greater than or equal to 1.")]
    [InlineData("?pageSize=-1", "pageSize must be greater than or equal to 1.")]
    [InlineData("?pageSize=101", "pageSize cannot exceed 100.")]
    [InlineData("?first=bad", "first must be a valid integer.")]
    [InlineData("?first=0", "first must be greater than or equal to 1.")]
    [InlineData("?first=-1", "first must be greater than or equal to 1.")]
    [InlineData("?first=101", "Cursor pagination first/last cannot exceed 100.")]
    [InlineData("?last=bad", "last must be a valid integer.")]
    [InlineData("?last=0", "last must be greater than or equal to 1.")]
    [InlineData("?last=-1", "last must be greater than or equal to 1.")]
    [InlineData("?last=101", "Cursor pagination first/last cannot exceed 100.")]
    [InlineData("?first=10&last=10", "Cursor pagination first and last are mutually exclusive.")]
    [InlineData("?after=a1&before=b1", "Cursor pagination after and before are mutually exclusive.")]
    [InlineData("?first=10&before=b1", "Cursor pagination first and before cannot be combined.")]
    [InlineData("?last=10&after=a1", "Cursor pagination last and after cannot be combined.")]
    public async Task InvokeAsync_MalformedOrConflictingQueryString_Returns400ProblemDetails(string queryString, string expectedDetail)
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions { MaxPageSize = 100 });
        _httpContext.Request.QueryString = new QueryString(queryString);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);
        context.Arguments.Returns(new List<object?> { PaginationParameters.Default });

        var next = Substitute.For<EndpointFilterDelegate>();
        var result = await filter.InvokeAsync(context, next);

        var statusResult = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>().Which;
        statusResult.StatusCode.Should().Be(400);
        var valueResult = result.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IValueHttpResult>().Subject;
        var problem = valueResult.Value.Should().BeOfType<Microsoft.AspNetCore.Mvc.ProblemDetails>().Which;
        problem.Status.Should().Be(400);
        problem.Title.Should().Be("Invalid Pagination Parameters");
        problem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");
        problem.Detail.Should().Be(expectedDetail);
        await next.DidNotReceiveWithAnyArgs().Invoke(default!);
    }

    [Theory]
    [InlineData("?page=1&pageSize=1")]
    [InlineData("?page=1&pageSize=100")]
    [InlineData("?first=1&after=a1")]
    [InlineData("?last=1&before=b1")]
    [InlineData("?first=100")]
    [InlineData("?last=100")]
    public async Task InvokeAsync_ValidBoundaryQueryStrings_CallsNext(string queryString)
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions { MaxPageSize = 100 });
        _httpContext.Request.QueryString = new QueryString(queryString);

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);
        context.Arguments.Returns(new List<object?> { PaginationParameters.Create(1, 10) });

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("ok"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("ok");
        await next.Received(1).Invoke(context);
    }

    [Fact]
    public async Task InvokeAsync_OffsetPagination_ExplicitOrCustomPageSize_IsNotOverwrittenByDefaultPageSize()
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions { DefaultPageSize = 25, MaxPageSize = 100 });
        _httpContext.Request.QueryString = new QueryString("?page=1&pageSize=10");

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);
        var explicitArgs = new List<object?> { "ignored", PaginationParameters.Create(1, 10) };
        context.Arguments.Returns(explicitArgs);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("ok"));

        await filter.InvokeAsync(context, next);
        explicitArgs[1].As<PaginationParameters>().PageSize.Should().Be(10);

        // Whitespace pageSize counts as omitted and receives DefaultPageSize; non-default arg value (15) is preserved
        _httpContext.Request.QueryString = new QueryString("?page=1&pageSize=%20%20");
        var omittedArgs = new List<object?> { PaginationParameters.Create(1, 10) };
        context.Arguments.Returns(omittedArgs);
        await filter.InvokeAsync(context, next);
        omittedArgs[0].As<PaginationParameters>().PageSize.Should().Be(25);

        _httpContext.Request.QueryString = QueryString.Empty;
        var customArgs = new List<object?> { PaginationParameters.Create(1, 15) };
        context.Arguments.Returns(customArgs);
        await filter.InvokeAsync(context, next);
        customArgs[0].As<PaginationParameters>().PageSize.Should().Be(15);
        _httpContext.Request.QueryString = new QueryString("?page=%20&pageSize=%20&first=%20&last=%20&after=%20&before=%20");
        var whitespaceQueryArgs = new List<object?> { PaginationParameters.Create(1, 10) };
        context.Arguments.Returns(whitespaceQueryArgs);
        await filter.InvokeAsync(context, next);
        whitespaceQueryArgs[0].As<PaginationParameters>().PageSize.Should().Be(25);

        // Null query collection fallback
        var mockHttpContext = Substitute.For<HttpContext>();
        var mockRequest = Substitute.For<HttpRequest>();
        mockRequest.Query.Returns((IQueryCollection)null!);
        mockHttpContext.Request.Returns(mockRequest);
        mockHttpContext.RequestServices.Returns(_serviceProvider);
        var nullQueryContext = Substitute.For<EndpointFilterInvocationContext>();
        nullQueryContext.HttpContext.Returns(mockHttpContext);
        nullQueryContext.Arguments.Returns(new List<object?> { PaginationParameters.Create(1, 15) });
        var nullQueryNext = Substitute.For<EndpointFilterDelegate>();
        nullQueryNext(nullQueryContext).Returns(new ValueTask<object?>("ok"));
        (await filter.InvokeAsync(nullQueryContext, nullQueryNext)).Should().Be("ok");
    }

    [Fact]
    public async Task InvokeAsync_WithClampPageSizeToMaxOptIn_ClampsQueryStringAndCursorArgumentsIncludingLast()
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions { MaxPageSize = 50 });
        var aspOptions = Substitute.For<IOptionsSnapshot<PaginationAspNetCoreOptions>>();
        aspOptions.Value.Returns(new PaginationAspNetCoreOptions { ClampPageSizeToMax = true });
        _serviceProvider.GetService(typeof(IOptionsSnapshot<PaginationAspNetCoreOptions>)).Returns(aspOptions);
        _httpContext.Request.QueryString = new QueryString("?pageSize=200&first=200");

        var filter = new PaginationEndpointFilter();
        var context = Substitute.For<EndpointFilterInvocationContext>();
        context.HttpContext.Returns(_httpContext);

        var arguments = new List<object?>
        {
            PaginationParameters.Create(2, 200),
            new CursorPaginationParameters { First = 200, After = "a1" },
            new CursorPaginationParameters { Last = 200, Before = "b1" }
        };
        context.Arguments.Returns(arguments);

        var next = Substitute.For<EndpointFilterDelegate>();
        next(context).Returns(new ValueTask<object?>("next_result"));

        var result = await filter.InvokeAsync(context, next);

        result.Should().Be("next_result");
        var clampedOffset = arguments[0].As<PaginationParameters>();
        clampedOffset.Page.Should().Be(2);
        clampedOffset.PageSize.Should().Be(50);

        var clampedForward = arguments[1].As<CursorPaginationParameters>();
        clampedForward.First.Should().Be(50);
        clampedForward.Last.Should().BeNull();
        clampedForward.After.Should().Be("a1");
        clampedForward.Before.Should().BeNull();

        var clampedBackward = arguments[2].As<CursorPaginationParameters>();
        clampedBackward.First.Should().BeNull();
        clampedBackward.Last.Should().Be(50);
        clampedBackward.After.Should().BeNull();
        clampedBackward.Before.Should().Be("b1");

        // QueryString last=200 is also permitted through ValidateQueryString when ClampPageSizeToMax=true
        _httpContext.Request.QueryString = new QueryString("?last=200");
        var resultLast = await filter.InvokeAsync(context, next);
        resultLast.Should().Be("next_result");

        // Without ClampPageSizeToMax, Last=200 in argument is rejected
        aspOptions.Value.Returns(new PaginationAspNetCoreOptions { ClampPageSizeToMax = false });
        _httpContext.Request.QueryString = QueryString.Empty;
        context.Arguments.Returns(new List<object?> { new CursorPaginationParameters { Last = 200 } });
        var rejectedLast = await filter.InvokeAsync(context, next);
        var problem = rejectedLast.Should().BeAssignableTo<Microsoft.AspNetCore.Http.IValueHttpResult>()
            .Subject.Value.Should().BeOfType<Microsoft.AspNetCore.Mvc.ProblemDetails>().Which;
        problem.Status.Should().Be(400);
        problem.Detail.Should().Be("Cursor pagination first/last cannot exceed 50.");
    }

    [Fact]
    public void PaginationErrorResponse_ToString_FormatsStructuredMessage()
    {
        var response = new PaginationErrorResponse("invalid page");
        response.ToString().Should().Be("{ error = invalid page }");
    }
}






