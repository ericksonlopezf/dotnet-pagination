// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides a model binder for <see cref="PaginationParameters"/> that extracts page and page size parameters from the request.
/// </summary>
public sealed class PaginationParametersModelBinder : IModelBinder
{
    private static readonly Action<ILogger, long, int, Exception?> LogDeepOffsetWarning =
        LoggerMessage.Define<long, int>(
            LogLevel.Warning,
            new EventId(1, nameof(PaginationParametersModelBinder)),
            "Pagination request requested an offset of {Offset} which exceeds the configured warning threshold of {Threshold}. This can cause severe performance degradation on large tables.");
    private readonly PaginationCoreOptions _options;
    private readonly PaginationAspNetCoreOptions _aspNetCoreOptions;
    private readonly ILogger<PaginationParametersModelBinder> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PaginationParametersModelBinder"/> class with the specified options and logger.
    /// </summary>
    /// <param name="options">The pagination options snapshot resolved per-request.</param>
    /// <param name="logger">The logger used for emitting deep offset warnings.</param>
    public PaginationParametersModelBinder(
        IOptionsSnapshot<PaginationCoreOptions> options,
        ILogger<PaginationParametersModelBinder> logger)
        : this(options, logger, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PaginationParametersModelBinder"/> class with the specified options and logger.
    /// </summary>
    /// <param name="options">The pagination core options snapshot resolved per-request.</param>
    /// <param name="logger">The logger used for emitting deep offset warnings.</param>
    /// <param name="aspNetCoreOptions">Optional ASP.NET Core pagination options controlling clamping vs rejection.</param>
    [ActivatorUtilitiesConstructor]
    public PaginationParametersModelBinder(
        IOptionsSnapshot<PaginationCoreOptions> options,
        ILogger<PaginationParametersModelBinder> logger,
        IOptionsSnapshot<PaginationAspNetCoreOptions>? aspNetCoreOptions)
    {
        _options = options.Value ?? new PaginationCoreOptions();
        _logger = logger;
        _aspNetCoreOptions = aspNetCoreOptions?.Value ?? new PaginationAspNetCoreOptions();
    }

    /// <inheritdoc />
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var pageValue = bindingContext.ValueProvider.GetValue("page");
        var pageSizeValue = bindingContext.ValueProvider.GetValue("pageSize");

        int page = 1;
        if (pageValue.FirstValue is { } p && !string.IsNullOrWhiteSpace(p))
        {
            if (!int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pg))
            {
                bindingContext.ModelState.AddModelError("page", "page must be a valid integer.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            if (pg < 1)
            {
                bindingContext.ModelState.AddModelError("page", "page must be greater than or equal to 1.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            page = pg;
        }

        int pageSize = _options.DefaultPageSize;
        if (pageSizeValue.FirstValue is { } ps && !string.IsNullOrWhiteSpace(ps))
        {
            if (!int.TryParse(ps, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pgs))
            {
                bindingContext.ModelState.AddModelError("pageSize", "pageSize must be a valid integer.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            if (pgs < 1)
            {
                bindingContext.ModelState.AddModelError("pageSize", "pageSize must be greater than or equal to 1.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            pageSize = pgs;
        }

        var maxPageSize = _options.MaxPageSize;
        if (pageSize > maxPageSize)
        {
            if (_aspNetCoreOptions.ClampPageSizeToMax)
            {
                pageSize = maxPageSize;
            }
            else
            {
                bindingContext.ModelState.AddModelError("pageSize", $"pageSize cannot exceed {maxPageSize}.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }
        }

        if (_options.DeepOffsetWarningThreshold > 0)
        {
            long offset = (page - 1L) * pageSize;
            if (offset > _options.DeepOffsetWarningThreshold)
            {
                LogDeepOffsetWarning(_logger, offset, _options.DeepOffsetWarningThreshold, null);
            }
        }

        bindingContext.Result = ModelBindingResult.Success(PaginationParameters.Create(page, pageSize));
        return Task.CompletedTask;
    }
}





