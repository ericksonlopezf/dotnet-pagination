// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides extension methods for <see cref="IServiceCollection"/> to register pagination services.
/// </summary>
public static class PaginationServiceCollectionExtensions
{
    /// <summary>
    /// Registers pagination services, options validation, and MVC model binder providers in the service collection.
    /// </summary>
    /// <remarks>
    /// Registers <see cref="IValidateOptions{TOptions}"/>, <see cref="ICursorEncoder"/>, <see cref="IPagedListFactory"/>,
    /// and <see cref="ICursorPagedListFactory"/> as singletons using <c>TryAddSingleton</c>, allowing repeated calls or
    /// prior custom registrations to remain intact. Registers <c>IHostedService</c> startup validation when the
    /// development HMAC encoder is active.
    /// </remarks>
    /// <param name="services">The service collection to register services into.</param>
    /// <param name="configure">An optional action to configure pagination core options.</param>
    /// <param name="configureAspNetCore">An optional action to configure ASP.NET Core-specific pagination options.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPagination(
        this IServiceCollection services,
        Action<PaginationCoreOptions>? configure = null,
        Action<PaginationAspNetCoreOptions>? configureAspNetCore = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // 1. Options — source-generated PaginationCoreOptionsValidator enforces all [Range] and IValidatableObject rules without reflection.
        var optionsBuilder = services.AddOptions<PaginationCoreOptions>();
        services.TryAddSingleton<IValidateOptions<PaginationCoreOptions>, PaginationCoreOptionsValidator>();
        optionsBuilder.ValidateOnStart();

        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        // 2. Cursor encoder (singleton — stateless).
        ICursorEncoder? configuredEncoder = null;
        if (configure is not null)
        {
            var probe = new PaginationCoreOptions();
            configure(probe);
            configuredEncoder = probe.Cursor.Encoder;
        }

        bool preRegisteredDevEncoder = services.Any(d =>
            d.ServiceType == typeof(ICursorEncoder)
            && d.ImplementationInstance is HmacCursorEncoder { IsDevelopmentDefault: true });

        bool isDevelopmentKey = preRegisteredDevEncoder
            || configuredEncoder is null
            || configuredEncoder is HmacCursorEncoder { IsDevelopmentDefault: true };

        configuredEncoder ??= HmacCursorEncoder.DevelopmentDefault;

        services.TryAddSingleton<ICursorEncoder>(configuredEncoder);

        if (isDevelopmentKey)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PaginationStartupSecurityWarning>(CreateSecurityWarning));
        }

        // 3. PagedList factories
        services.TryAddSingleton<IPagedListFactory>(DefaultPagedListFactory.Instance);
        services.TryAddSingleton<ICursorPagedListFactory>(DefaultPagedListFactory.Instance);

        // 4. ASP.NET Core options & MVC model binder (MVC / Razor Pages / API Controllers).
        var aspNetCoreOptionsBuilder = services.AddOptions<PaginationAspNetCoreOptions>();
        if (configureAspNetCore is not null)
        {
            aspNetCoreOptionsBuilder.Configure(configureAspNetCore);
        }

        var aspNetCoreOptions = new PaginationAspNetCoreOptions();
        configureAspNetCore?.Invoke(aspNetCoreOptions);
        int binderIndex = aspNetCoreOptions.ModelBinderProviderInsertIndex ?? 0;
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options =>
        {
            if (binderIndex < 0 || binderIndex >= options.ModelBinderProviders.Count)
            {
                options.ModelBinderProviders.Add(new PaginationParametersModelBinderProvider());
            }
            else
            {
                options.ModelBinderProviders.Insert(binderIndex, new PaginationParametersModelBinderProvider());
            }
        });

        return services;
    }

    /// <summary>
    /// Registers the default <see cref="ICursorEncoder"/> as a singleton into the service collection.
    /// </summary>
    /// <remarks>
    /// Uses <c>TryAddSingleton</c> so an existing <see cref="ICursorEncoder"/> registration is preserved, and registers
    /// a startup security check that fails closed in production environments unless a custom key is configured.
    /// </remarks>
    /// <param name="services">The service collection to register the encoder into.</param>
    /// <returns>The configured <see cref="IServiceCollection"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPaginationCursorEncoder(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<ICursorEncoder>(HmacCursorEncoder.DevelopmentDefault);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PaginationStartupSecurityWarning>(CreateSecurityWarning));
        return services;
    }

    private static PaginationStartupSecurityWarning CreateSecurityWarning(IServiceProvider sp) =>
        new(
            sp.GetService<ICursorEncoder>(),
            sp.GetService<IHostEnvironment>(),
            sp.GetService<IOptions<PaginationCoreOptions>>()?.Value,
            sp.GetService<ILoggerFactory>());
}

