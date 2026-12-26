// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides an endpoint filter for Minimal APIs that enforces pagination configuration limits
/// symmetrically with MVC model binding behavior.
/// </summary>
public class PaginationEndpointFilter : IEndpointFilter
{
    private const string Rfc9110BadRequestType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";
    private static readonly string[] ClampableQueryKeys = ["pageSize", "first", "last"];
    private static readonly Action<ILogger, long, int, Exception?> LogDeepOffsetWarning =
        LoggerMessage.Define<long, int>(
            LogLevel.Warning,
            new EventId(1, nameof(PaginationEndpointFilter)),
            "Pagination request requested an offset of {Offset} which exceeds the configured warning threshold of {Threshold}. This can cause severe performance degradation on large tables.");

    /// <summary>
    /// Validates pagination query string parameters, applies configured default and maximum page size limits, and invokes the next endpoint filter or handler.
    /// </summary>
    /// <param name="context">The <see cref="EndpointFilterInvocationContext"/> associated with the current HTTP request.</param>
    /// <param name="next">The delegate representing the next filter or endpoint handler in the pipeline.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) filter execution. The result contains a validation problem response if pagination parameters are invalid, or the result returned by <paramref name="next"/>.
    /// </returns>
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var optionsSnapshot = services.GetService<IOptionsSnapshot<PaginationCoreOptions>>();
        var aspNetCoreOptionsSnapshot = services.GetService<IOptionsSnapshot<PaginationAspNetCoreOptions>>();
        var logger = services.GetService<ILogger<PaginationEndpointFilter>>();

        var options = optionsSnapshot?.Value ?? new PaginationCoreOptions();
        var aspNetCoreOptions = aspNetCoreOptionsSnapshot?.Value ?? new PaginationAspNetCoreOptions();
        var query = context.HttpContext.Request.Query;

        var queryValidationError = ValidateQueryString(query, options, aspNetCoreOptions);
        if (queryValidationError is not null)
        {
            return queryValidationError;
        }

        bool hasExplicitPageSize = query is not null && TryGetQueryValue(query, "pageSize", out _);

        for (int i = 0; i < context.Arguments.Count; i++)
        {
            var argument = context.Arguments[i];

            if (argument is PaginationParameters offsetParams)
            {
                int page = offsetParams.Page;
                int pageSize = offsetParams.PageSize;

                if (!hasExplicitPageSize
                    && pageSize == PaginationParameters.Default.PageSize
                    && options.DefaultPageSize != PaginationParameters.Default.PageSize)
                {
                    pageSize = options.DefaultPageSize;
                    context.Arguments[i] = PaginationParameters.Create(page, pageSize);
                }

                if (pageSize > options.MaxPageSize)
                {
                    if (aspNetCoreOptions.ClampPageSizeToMax)
                    {
                        pageSize = options.MaxPageSize;
                        context.Arguments[i] = PaginationParameters.Create(page, pageSize);
                    }
                    else
                    {
                        return CreateBadRequestProblem($"pageSize cannot exceed {options.MaxPageSize}.");
                    }
                }

                if (options.DeepOffsetWarningThreshold > 0)
                {
                    long offset = (page - 1L) * pageSize;
                    if (offset > options.DeepOffsetWarningThreshold && logger is not null)
                    {
                        LogDeepOffsetWarning(logger, offset, options.DeepOffsetWarningThreshold, null);
                    }
                }
            }
            else if (argument is CursorPaginationParameters cursorParams)
            {
                var pageSize = cursorParams.GetPageSize(options.DefaultPageSize);
                if (pageSize > options.MaxPageSize)
                {
                    if (aspNetCoreOptions.ClampPageSizeToMax)
                    {
                        context.Arguments[i] = new CursorPaginationParameters
                        {
                            First = cursorParams.First.HasValue ? Math.Min(cursorParams.First.Value, options.MaxPageSize) : null,
                            Last = cursorParams.Last.HasValue ? Math.Min(cursorParams.Last.Value, options.MaxPageSize) : null,
                            After = cursorParams.After,
                            Before = cursorParams.Before
                        };
                    }
                    else
                    {
                        return CreateBadRequestProblem($"Cursor pagination first/last cannot exceed {options.MaxPageSize}.");
                    }
                }
            }
        }

        return await next(context).ConfigureAwait(false);
    }

    internal static IResult? ValidateQueryString(
        IQueryCollection query,
        PaginationCoreOptions options,
        PaginationAspNetCoreOptions aspNetCoreOptions)
    {
        if (query is null || query.Count == 0)
        {
            return null;
        }

        if (TryGetQueryValue(query, "page", out var pageRaw))
        {
            if (!int.TryParse(pageRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var page))
            {
                return CreateBadRequestProblem("page must be a valid integer.");
            }

            if (page < 1)
            {
                return CreateBadRequestProblem("page must be greater than or equal to 1.");
            }
        }

        if (TryGetQueryValue(query, "pageSize", out var pageSizeRaw))
        {
            if (!int.TryParse(pageSizeRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pageSize))
            {
                return CreateBadRequestProblem("pageSize must be a valid integer.");
            }

            if (pageSize < 1)
            {
                return CreateBadRequestProblem("pageSize must be greater than or equal to 1.");
            }

            if (!aspNetCoreOptions.ClampPageSizeToMax && pageSize > options.MaxPageSize)
            {
                return CreateBadRequestProblem($"pageSize cannot exceed {options.MaxPageSize}.");
            }
        }

        bool hasFirst = TryGetQueryValue(query, "first", out var firstRaw);
        if (hasFirst)
        {
            if (!int.TryParse(firstRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var first))
            {
                return CreateBadRequestProblem("first must be a valid integer.");
            }

            if (first < 1)
            {
                return CreateBadRequestProblem("first must be greater than or equal to 1.");
            }

            if (!aspNetCoreOptions.ClampPageSizeToMax && first > options.MaxPageSize)
            {
                return CreateBadRequestProblem($"Cursor pagination first/last cannot exceed {options.MaxPageSize}.");
            }
        }

        bool hasLast = TryGetQueryValue(query, "last", out var lastRaw);
        if (hasLast)
        {
            if (!int.TryParse(lastRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var last))
            {
                return CreateBadRequestProblem("last must be a valid integer.");
            }

            if (last < 1)
            {
                return CreateBadRequestProblem("last must be greater than or equal to 1.");
            }

            if (!aspNetCoreOptions.ClampPageSizeToMax && last > options.MaxPageSize)
            {
                return CreateBadRequestProblem($"Cursor pagination first/last cannot exceed {options.MaxPageSize}.");
            }
        }

        bool hasAfter = TryGetQueryValue(query, "after", out _);
        bool hasBefore = TryGetQueryValue(query, "before", out _);

        if (hasFirst && hasLast)
        {
            return CreateBadRequestProblem("Cursor pagination first and last are mutually exclusive.");
        }

        if (hasAfter && hasBefore)
        {
            return CreateBadRequestProblem("Cursor pagination after and before are mutually exclusive.");
        }

        if (hasFirst && hasBefore)
        {
            return CreateBadRequestProblem("Cursor pagination first and before cannot be combined.");
        }

        if (hasLast && hasAfter)
        {
            return CreateBadRequestProblem("Cursor pagination last and after cannot be combined.");
        }

        return null;
    }

    internal static void ClampOversizedQueryValues(HttpRequest request, IQueryCollection query, int maxPageSize)
    {
        bool needsRewrite = false;
        foreach (string key in ClampableQueryKeys)
        {
            if (TryGetQueryValue(query, key, out var raw)
                && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && parsed > maxPageSize)
            {
                needsRewrite = true;
                break;
            }
        }

        if (!needsRewrite)
        {
            return;
        }

        var rewritten = new System.Collections.Generic.Dictionary<string, Microsoft.Extensions.Primitives.StringValues>(query.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in query)
        {
            rewritten[kvp.Key] = kvp.Value;
        }

        string clamped = maxPageSize.ToString(CultureInfo.InvariantCulture);
        foreach (string key in ClampableQueryKeys)
        {
            if (TryGetQueryValue(query, key, out var raw)
                && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && parsed > maxPageSize)
            {
                rewritten[key] = clamped;
            }
        }

        request.Query = new QueryCollection(rewritten);
    }

    private static bool TryGetQueryValue(IQueryCollection query, string key, out string value)
    {
        if (query.TryGetValue(key, out var values))
        {
            var raw = values.ToString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                value = raw;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static IResult CreateBadRequestProblem(string detail) =>
        Results.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid Pagination Parameters",
            type: Rfc9110BadRequestType);
}
