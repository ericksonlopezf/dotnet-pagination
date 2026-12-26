// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides extension methods for registering pagination validation filters on Minimal API endpoints.
/// </summary>
public static class PaginationEndpointExtensions
{
    /// <summary>
    /// Adds pagination validation endpoint filters and pre-binding query validation to the route handler builder.
    /// </summary>
    /// <param name="builder">The route handler builder to configure.</param>
    /// <returns>The configured <see cref="RouteHandlerBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static RouteHandlerBuilder AddPaginationValidation(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddEndpointFilter<PaginationEndpointFilter>();
        ((IEndpointConventionBuilder)builder).Finally(ApplyPreBindingValidationConvention);
        return builder;
    }

    /// <summary>
    /// Adds pagination validation endpoint filters and pre-binding query validation to the route group builder.
    /// </summary>
    /// <param name="builder">The route group builder to configure.</param>
    /// <returns>The configured <see cref="RouteGroupBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static RouteGroupBuilder AddPaginationValidation(this RouteGroupBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddEndpointFilter<PaginationEndpointFilter>();
        ((IEndpointConventionBuilder)builder).Finally(ApplyPreBindingValidationConvention);
        return builder;
    }

    private static void ApplyPreBindingValidationConvention(EndpointBuilder endpointBuilder)
    {
        var innerDelegate = endpointBuilder.RequestDelegate;
        if (innerDelegate is null)
        {
            return;
        }

        endpointBuilder.RequestDelegate = async httpContext =>
        {
            var services = httpContext.RequestServices;
            var options = services.GetService<IOptionsSnapshot<PaginationCoreOptions>>()?.Value ?? new PaginationCoreOptions();
            var aspNetCoreOptions = services.GetService<IOptionsSnapshot<PaginationAspNetCoreOptions>>()?.Value ?? new PaginationAspNetCoreOptions();
            var query = httpContext.Request.Query;

            var validationError = PaginationEndpointFilter.ValidateQueryString(query, options, aspNetCoreOptions);
            if (validationError is not null)
            {
                await validationError.ExecuteAsync(httpContext).ConfigureAwait(false);
                return;
            }

            if (aspNetCoreOptions.ClampPageSizeToMax && query is { Count: > 0 })
            {
                PaginationEndpointFilter.ClampOversizedQueryValues(httpContext.Request, query, options.MaxPageSize);
            }

            await innerDelegate(httpContext).ConfigureAwait(false);
        };
    }
}

