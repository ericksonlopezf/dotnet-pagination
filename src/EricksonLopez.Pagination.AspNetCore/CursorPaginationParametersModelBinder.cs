// Copyright © Erickson Lopez. MIT License.
using System.Globalization;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides a model binder for <see cref="CursorPaginationParameters"/> that extracts cursor pagination parameters from the request.
/// </summary>
public sealed class CursorPaginationParametersModelBinder : IModelBinder
{
    private readonly PaginationCoreOptions _options;
    private readonly PaginationAspNetCoreOptions _aspNetCoreOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="CursorPaginationParametersModelBinder"/> class with the specified options.
    /// </summary>
    /// <param name="options">The pagination options snapshot resolved per-request.</param>
    public CursorPaginationParametersModelBinder(IOptionsSnapshot<PaginationCoreOptions> options)
        : this(options, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CursorPaginationParametersModelBinder"/> class with the specified options.
    /// </summary>
    /// <param name="options">The pagination core options snapshot resolved per-request.</param>
    /// <param name="aspNetCoreOptions">Optional ASP.NET Core pagination options controlling clamping vs rejection.</param>
    [ActivatorUtilitiesConstructor]
    public CursorPaginationParametersModelBinder(
        IOptionsSnapshot<PaginationCoreOptions> options,
        IOptionsSnapshot<PaginationAspNetCoreOptions>? aspNetCoreOptions)
    {
        _options = options.Value ?? new PaginationCoreOptions();
        _aspNetCoreOptions = aspNetCoreOptions?.Value ?? new PaginationAspNetCoreOptions();
    }

    /// <inheritdoc />
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var firstValue = bindingContext.ValueProvider.GetValue("first");
        var lastValue = bindingContext.ValueProvider.GetValue("last");
        var afterValue = bindingContext.ValueProvider.GetValue("after");
        var beforeValue = bindingContext.ValueProvider.GetValue("before");

        int? first = null;
        if (firstValue.FirstValue is { } f && !string.IsNullOrWhiteSpace(f))
        {
            if (!int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedFirst))
            {
                bindingContext.ModelState.AddModelError("first", "first must be a valid integer.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            if (parsedFirst < 1)
            {
                bindingContext.ModelState.AddModelError("first", "first must be greater than or equal to 1.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            first = parsedFirst;
        }

        int? last = null;
        if (lastValue.FirstValue is { } l && !string.IsNullOrWhiteSpace(l))
        {
            if (!int.TryParse(l, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLast))
            {
                bindingContext.ModelState.AddModelError("last", "last must be a valid integer.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            if (parsedLast < 1)
            {
                bindingContext.ModelState.AddModelError("last", "last must be greater than or equal to 1.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            last = parsedLast;
        }

        string? after = string.IsNullOrWhiteSpace(afterValue.FirstValue) ? null : afterValue.FirstValue;
        string? before = string.IsNullOrWhiteSpace(beforeValue.FirstValue) ? null : beforeValue.FirstValue;

        if (first.HasValue && last.HasValue)
        {
            bindingContext.ModelState.AddModelError("first", "first and last are mutually exclusive.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        if (after is not null && before is not null)
        {
            bindingContext.ModelState.AddModelError("after", "after and before are mutually exclusive.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        if (first.HasValue && before is not null)
        {
            bindingContext.ModelState.AddModelError("first", "first and before cannot be combined.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        if (last.HasValue && after is not null)
        {
            bindingContext.ModelState.AddModelError("last", "last and after cannot be combined.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        var maxPageSize = _options.MaxPageSize;
        if (first.HasValue && first.Value > maxPageSize)
        {
            if (_aspNetCoreOptions.ClampPageSizeToMax)
            {
                first = maxPageSize;
            }
            else
            {
                bindingContext.ModelState.AddModelError("first", $"first cannot exceed {maxPageSize}.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }
        }

        if (last.HasValue && last.Value > maxPageSize)
        {
            if (_aspNetCoreOptions.ClampPageSizeToMax)
            {
                last = maxPageSize;
            }
            else
            {
                bindingContext.ModelState.AddModelError("last", $"last cannot exceed {maxPageSize}.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }
        }

        bindingContext.Result = ModelBindingResult.Success(new CursorPaginationParameters
        {
            First = first,
            Last = last,
            After = after,
            Before = before
        });

        return Task.CompletedTask;
    }
}
