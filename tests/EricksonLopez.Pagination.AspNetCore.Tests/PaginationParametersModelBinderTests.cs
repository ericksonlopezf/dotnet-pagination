// Copyright © Erickson Lopez. MIT License.
#pragma warning disable CA1848, CA2254
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationParametersModelBinderTests
{
    private readonly IOptionsSnapshot<PaginationCoreOptions> _optionsSnapshot;
    private readonly ILogger<PaginationParametersModelBinder> _logger;

    public PaginationParametersModelBinderTests()
    {
        _optionsSnapshot = Substitute.For<IOptionsSnapshot<PaginationCoreOptions>>();
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 100,
            DeepOffsetWarningThreshold = 1000
        });

        _logger = Substitute.For<ILogger<PaginationParametersModelBinder>>();
        _logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
    }

    [Fact]
    public async Task BindModelAsync_BindsDefaultValues_WhenNoProvidersSupplied()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider(null, null),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<PaginationParameters>();
        model.Page.Should().Be(1);
        model.PageSize.Should().Be(10);
    }

    [Fact]
    public async Task BindModelAsync_BindsProvidedValues()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("2", "50"),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<PaginationParameters>();
        model.Page.Should().Be(2);
        model.PageSize.Should().Be(50);
    }

    [Theory]
    [InlineData("0", "10", "page", "page must be greater than or equal to 1.")]
    [InlineData("-1", "10", "page", "page must be greater than or equal to 1.")]
    [InlineData("1", "0", "pageSize", "pageSize must be greater than or equal to 1.")]
    [InlineData("1", "-5", "pageSize", "pageSize must be greater than or equal to 1.")]
    public async Task BindModelAsync_Fails_WhenValuesAreInvalid(string pageStr, string pageSizeStr, string expectedErrorKey, string expectedMessage)
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider(pageStr, pageSizeStr),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeFalse();
        context.ModelState.ErrorCount.Should().BeGreaterThan(0);
        context.ModelState.ContainsKey(expectedErrorKey).Should().BeTrue();
        context.ModelState[expectedErrorKey]!.Errors.Select(e => e.ErrorMessage).Should().Contain(expectedMessage);
    }

    [Fact]
    public async Task BindModelAsync_LogsWarning_WhenOffsetExceedsThreshold()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("102", "10"), // Offset = (102-1) * 10 = 1010 > 1000
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();

        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("exceeds the configured warning threshold")),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task BindModelAsync_BindsValues_AtBoundary()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1", "100"), // page=1, pageSize=MaxPageSize
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<PaginationParameters>();
        model.Page.Should().Be(1);
        model.PageSize.Should().Be(100);
    }

    [Fact]
    public async Task BindModelAsync_RejectsPageSize_WhenValuesExceedMaxPageSize_ByDefault()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1", "101"),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeFalse();
        context.ModelState.ContainsKey("pageSize").Should().BeTrue();
        context.ModelState["pageSize"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("pageSize cannot exceed 100.");
    }

    [Fact]
    public async Task BindModelAsync_ClampsPageSize_WhenClampPageSizeToMaxOptInEnabled()
    {
        var aspOptions = Substitute.For<IOptionsSnapshot<PaginationAspNetCoreOptions>>();
        aspOptions.Value.Returns(new PaginationAspNetCoreOptions { ClampPageSizeToMax = true });
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger, aspOptions);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1", "101"),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<PaginationParameters>();
        model.PageSize.Should().Be(100);
    }

    [Fact]
    public async Task BindModelAsync_DoesNotLogWarning_WhenOffsetIsExactThreshold()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("101", "10"), // Offset = (101-1) * 10 = 1000 == 1000
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        _logger.DidNotReceiveWithAnyArgs().Log(default, default, default, default, default!);
    }

    [Fact]
    public async Task BindModelAsync_DoesNotLogWarning_WhenThresholdIsNegative()
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 100,
            DeepOffsetWarningThreshold = -1
        });

        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1000", "100"), // Massive offset, but threshold is -1
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
    }

    [Fact]
    public async Task BindModelAsync_DoesNotLogWarning_WhenThresholdIsZero()
    {
        _optionsSnapshot.Value.Returns(new PaginationCoreOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 100,
            DeepOffsetWarningThreshold = 0 // 0 means disabled
        });

        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1000", "100"), // Massive offset
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        _logger.DidNotReceiveWithAnyArgs().Log(default, default, default, default, default!);
    }

    [Fact]
    public async Task BindModelAsync_BindsValues_AtLowerBoundary()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1", "1"), // Minimum allowed values
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<PaginationParameters>();
        model.Page.Should().Be(1);
        model.PageSize.Should().Be(1);
    }

    [Fact]
    public async Task Cursor_BindModelAsync_BindsDefaultValues_WhenNoProvidersSupplied()
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, null, null, null),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeTrue();
        var model = context.Result.Model.As<CursorPaginationParameters>();
        model.First.Should().BeNull();
        model.Last.Should().BeNull();
        model.After.Should().BeNull();
        model.Before.Should().BeNull();
    }

    [Fact]
    public async Task Cursor_BindModelAsync_BindsForwardAndBackwardValuesIndependently()
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);

        var forwardContext = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("20", null, "enc_after", null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(forwardContext);
        forwardContext.Result.IsModelSet.Should().BeTrue();
        var forwardModel = forwardContext.Result.Model.As<CursorPaginationParameters>();
        forwardModel.First.Should().Be(20);
        forwardModel.After.Should().Be("enc_after");
        forwardModel.Last.Should().BeNull();
        forwardModel.Before.Should().BeNull();

        var backwardContext = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "30", null, "enc_before"),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(backwardContext);
        backwardContext.Result.IsModelSet.Should().BeTrue();
        var backwardModel = backwardContext.Result.Model.As<CursorPaginationParameters>();
        backwardModel.Last.Should().Be(30);
        backwardModel.Before.Should().Be("enc_before");
        backwardModel.First.Should().BeNull();
        backwardModel.After.Should().BeNull();
    }

    [Theory]
    [InlineData("10", "10", null, null, "first", "first and last are mutually exclusive.")]
    [InlineData("10", null, null, "b1", "first", "first and before cannot be combined.")]
    [InlineData(null, "10", "a1", null, "last", "last and after cannot be combined.")]
    [InlineData(null, null, "a1", "b1", "after", "after and before are mutually exclusive.")]
    public async Task Cursor_BindModelAsync_RejectsMutuallyExclusiveParameters(
        string? first,
        string? last,
        string? after,
        string? before,
        string expectedKey,
        string expectedMessage)
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(first, last, after, before),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeFalse();
        context.ModelState.ContainsKey(expectedKey).Should().BeTrue();
        context.ModelState[expectedKey]!.Errors.Select(e => e.ErrorMessage).Should().Contain(expectedMessage);
    }

    [Theory]
    [InlineData("0", null, "first", "first must be greater than or equal to 1.")]
    [InlineData("-1", null, "first", "first must be greater than or equal to 1.")]
    [InlineData(null, "0", "last", "last must be greater than or equal to 1.")]
    [InlineData(null, "-5", "last", "last must be greater than or equal to 1.")]
    public async Task Cursor_BindModelAsync_Fails_WhenValuesAreInvalid(
        string? firstStr,
        string? lastStr,
        string expectedErrorKey,
        string expectedMessage)
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);
        var context = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(firstStr, lastStr, null, null),
            ModelState = new ModelStateDictionary()
        };

        await binder.BindModelAsync(context);

        context.Result.IsModelSet.Should().BeFalse();
        context.ModelState.ErrorCount.Should().BeGreaterThan(0);
        context.ModelState.ContainsKey(expectedErrorKey).Should().BeTrue();
        context.ModelState[expectedErrorKey]!.Errors.Select(e => e.ErrorMessage).Should().Contain(expectedMessage);
    }

    [Fact]
    public void Provider_ReturnsBinder_ForPaginationParameters()
    {
        var provider = new PaginationParametersModelBinderProvider();
        var context = new DefaultModelBinderProviderContext(typeof(PaginationParameters));

        var binder = provider.GetBinder(context);
        binder.Should().BeOfType<BinderTypeModelBinder>();
    }

    [Fact]
    public void Provider_ReturnsBinder_ForCursorPaginationParameters()
    {
        var provider = new PaginationParametersModelBinderProvider();
        var context = new DefaultModelBinderProviderContext(typeof(CursorPaginationParameters));

        var binder = provider.GetBinder(context);
        binder.Should().BeOfType<BinderTypeModelBinder>();
    }

    [Fact]
    public void Provider_ReturnsNull_ForOtherTypes()
    {
        var provider = new PaginationParametersModelBinderProvider();
        var context = new DefaultModelBinderProviderContext(typeof(string));

        var binder = provider.GetBinder(context);
        binder.Should().BeNull();
    }

    [Fact]
    public void Provider_ReturnsBinder_ForFilterParameters()
    {
        var provider = new PaginationParametersModelBinderProvider();
        var context = new DefaultModelBinderProviderContext(typeof(FilterParameters));

        var binder = provider.GetBinder(context);
        binder.Should().BeOfType<BinderTypeModelBinder>();
    }

    [Fact]
    public void Provider_ReturnsBinder_ForSortParameters()
    {
        var provider = new PaginationParametersModelBinderProvider();
        var context = new DefaultModelBinderProviderContext(typeof(SortParameters));

        var binder = provider.GetBinder(context);
        binder.Should().BeOfType<BinderTypeModelBinder>();
    }

    [Fact]
    public void Provider_Throws_WhenContextIsNull()
    {
        var provider = new PaginationParametersModelBinderProvider();
        Action act = () => provider.GetBinder(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    private sealed class SimpleValueProvider : IValueProvider
    {
        private readonly string? _page;
        private readonly string? _pageSize;

        public SimpleValueProvider(string? page, string? pageSize)
        {
            _page = page;
            _pageSize = pageSize;
        }

        public bool ContainsPrefix(string prefix) => true;

        public ValueProviderResult GetValue(string key)
        {
            if (key == "page" && _page != null) return new ValueProviderResult(_page);
            if (key == "pageSize" && _pageSize != null) return new ValueProviderResult(_pageSize);
            return ValueProviderResult.None;
        }
    }

    private sealed class CursorValueProvider : IValueProvider
    {
        private readonly string? _first;
        private readonly string? _last;
        private readonly string? _after;
        private readonly string? _before;

        public CursorValueProvider(string? first, string? last, string? after, string? before)
        {
            _first = first;
            _last = last;
            _after = after;
            _before = before;
        }

        public bool ContainsPrefix(string prefix) => true;

        public ValueProviderResult GetValue(string key)
        {
            if (key == "first" && _first != null) return new ValueProviderResult(_first);
            if (key == "last" && _last != null) return new ValueProviderResult(_last);
            if (key == "after" && _after != null) return new ValueProviderResult(_after);
            if (key == "before" && _before != null) return new ValueProviderResult(_before);
            return ValueProviderResult.None;
        }
    }

    private sealed class DefaultModelBinderProviderContext : ModelBinderProviderContext
    {
        private readonly ModelMetadata _metadata;

        public DefaultModelBinderProviderContext(Type modelType)
        {
            _metadata = Substitute.For<ModelMetadata>(ModelMetadataIdentity.ForType(modelType));
        }

        public override BindingInfo BindingInfo => new BindingInfo();
        public override IModelMetadataProvider MetadataProvider => null!;
        public override ModelMetadata Metadata => _metadata;
        public override IServiceProvider Services => null!;
        public override IModelBinder CreateBinder(ModelMetadata metadata) => null!;
    }

    [Fact]
    public async Task Cursor_BindModelAsync_BindsValues_AtLowerBoundary()
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);

        var ctxFirst = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("1", null, null, null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(ctxFirst);
        ctxFirst.Result.IsModelSet.Should().BeTrue();
        ctxFirst.Result.Model.As<CursorPaginationParameters>().First.Should().Be(1);

        var ctxLast = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "1", null, null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(ctxLast);
        ctxLast.Result.IsModelSet.Should().BeTrue();
        ctxLast.Result.Model.As<CursorPaginationParameters>().Last.Should().Be(1);
    }

    [Fact]
    public async Task Cursor_BindModelAsync_BindsValues_AtUpperBoundary()
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);

        var ctxFirst = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("100", null, null, null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(ctxFirst);
        ctxFirst.Result.IsModelSet.Should().BeTrue();
        ctxFirst.Result.Model.As<CursorPaginationParameters>().First.Should().Be(100);

        var ctxLast = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "100", null, null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(ctxLast);
        ctxLast.Result.IsModelSet.Should().BeTrue();
        ctxLast.Result.Model.As<CursorPaginationParameters>().Last.Should().Be(100);
    }

    [Fact]
    public async Task Cursor_BindModelAsync_RejectsExceedingMaxPageSize_ByDefault_AndClampsWhenOptedIn()
    {
        var defaultBinder = new CursorPaginationParametersModelBinder(_optionsSnapshot);
        var ctxRejectFirst = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("150", null, null, null),
            ModelState = new ModelStateDictionary()
        };
        await defaultBinder.BindModelAsync(ctxRejectFirst);
        ctxRejectFirst.Result.IsModelSet.Should().BeFalse();
        ctxRejectFirst.ModelState.ContainsKey("first").Should().BeTrue();
        ctxRejectFirst.ModelState["first"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("first cannot exceed 100.");

        var ctxRejectLast = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "200", null, null),
            ModelState = new ModelStateDictionary()
        };
        await defaultBinder.BindModelAsync(ctxRejectLast);
        ctxRejectLast.Result.IsModelSet.Should().BeFalse();
        ctxRejectLast.ModelState.ContainsKey("last").Should().BeTrue();
        ctxRejectLast.ModelState["last"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("last cannot exceed 100.");

        var aspOptions = Substitute.For<IOptionsSnapshot<PaginationAspNetCoreOptions>>();
        aspOptions.Value.Returns(new PaginationAspNetCoreOptions { ClampPageSizeToMax = true });
        var clampBinder = new CursorPaginationParametersModelBinder(_optionsSnapshot, aspOptions);

        var ctxClampFirst = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("150", null, null, null),
            ModelState = new ModelStateDictionary()
        };
        await clampBinder.BindModelAsync(ctxClampFirst);
        ctxClampFirst.Result.IsModelSet.Should().BeTrue();
        ctxClampFirst.Result.Model.As<CursorPaginationParameters>().First.Should().Be(100);

        var ctxClampLast = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "200", null, null),
            ModelState = new ModelStateDictionary()
        };
        await clampBinder.BindModelAsync(ctxClampLast);
        ctxClampLast.Result.IsModelSet.Should().BeTrue();
        ctxClampLast.Result.Model.As<CursorPaginationParameters>().Last.Should().Be(100);
    }

    [Fact]
    public async Task BindModelAsync_WhenNonNumericStringsProvided_FailsWithModelError()
    {
        var binder = new PaginationParametersModelBinder(_optionsSnapshot, _logger);
        var badPageCtx = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("not-a-number", "10"),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(badPageCtx);
        badPageCtx.Result.IsModelSet.Should().BeFalse();
        badPageCtx.ModelState.ContainsKey("page").Should().BeTrue();
        badPageCtx.ModelState["page"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("page must be a valid integer.");

        var badSizeCtx = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("1", "also-not-a-number"),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(badSizeCtx);
        badSizeCtx.Result.IsModelSet.Should().BeFalse();
        badSizeCtx.ModelState.ContainsKey("pageSize").Should().BeTrue();
        badSizeCtx.ModelState["pageSize"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("pageSize must be a valid integer.");
    }

    [Fact]
    public async Task Cursor_BindModelAsync_WhenNonNumericStringsProvided_FailsWithModelError()
    {
        var binder = new CursorPaginationParametersModelBinder(_optionsSnapshot);
        var badFirstCtx = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("not-a-number", null, "curA", null),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(badFirstCtx);
        badFirstCtx.Result.IsModelSet.Should().BeFalse();
        badFirstCtx.ModelState.ContainsKey("first").Should().BeTrue();
        badFirstCtx.ModelState["first"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("first must be a valid integer.");

        var badLastCtx = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider(null, "also-not-a-number", null, "curB"),
            ModelState = new ModelStateDictionary()
        };
        await binder.BindModelAsync(badLastCtx);
        badLastCtx.Result.IsModelSet.Should().BeFalse();
        badLastCtx.ModelState.ContainsKey("last").Should().BeTrue();
        badLastCtx.ModelState["last"]!.Errors.Select(e => e.ErrorMessage).Should().Contain("last must be a valid integer.");
    }

    [Fact]
    public async Task Binders_WithNullOptionsSnapshotValueAndWhitespaceCursors_UseDefaultsSafely()
    {
        var nullOptions = Substitute.For<IOptionsSnapshot<PaginationCoreOptions>>();
        nullOptions.Value.Returns((PaginationCoreOptions)null!);

        var offsetBinder = new PaginationParametersModelBinder(nullOptions, _logger);
        var offsetCtx = new DefaultModelBindingContext
        {
            ValueProvider = new SimpleValueProvider("  ", "  "),
            ModelState = new ModelStateDictionary()
        };
        await offsetBinder.BindModelAsync(offsetCtx);
        offsetCtx.Result.IsModelSet.Should().BeTrue();
        offsetCtx.Result.Model.As<PaginationParameters>().Page.Should().Be(1);
        offsetCtx.Result.Model.As<PaginationParameters>().PageSize.Should().Be(10);

        var cursorBinder = new CursorPaginationParametersModelBinder(nullOptions);
        var cursorCtx = new DefaultModelBindingContext
        {
            ValueProvider = new CursorValueProvider("  ", "  ", "   ", "   "),
            ModelState = new ModelStateDictionary()
        };
        await cursorBinder.BindModelAsync(cursorCtx);
        cursorCtx.Result.IsModelSet.Should().BeTrue();
        var cursorModel = cursorCtx.Result.Model.As<CursorPaginationParameters>();
        cursorModel.First.Should().BeNull();
        cursorModel.Last.Should().BeNull();
        cursorModel.After.Should().BeNull();
        cursorModel.Before.Should().BeNull();
    }
}





