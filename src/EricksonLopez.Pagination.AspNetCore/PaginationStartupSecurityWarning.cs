// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides an <see cref="IHostedService"/> that enforces production cursor-signing security
/// and emits a one-time warning in non-production environments when the fallback development
/// HMAC key is active.
/// </summary>
/// <remarks>
/// SEC-1: The development HMAC key provides NO tamper protection because it is a hardcoded fallback value.
/// In Production environments, startup fails closed with <see cref="InvalidOperationException"/> unless a
/// cryptographic key is configured or <see cref="PaginationCoreOptions.AllowDevelopmentDefaultInProduction"/> is explicitly enabled.
/// </remarks>
internal sealed class PaginationStartupSecurityWarning : IHostedService
{
    private static readonly Action<ILogger, Exception?> LogDevelopmentDefaultWarning =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(1, nameof(PaginationStartupSecurityWarning)),
            "[EricksonLopez.Pagination] SECURITY: The library is using a fallback development HMAC key for cursor signing. " +
            "This key is hardcoded and provides NO security against cursor forgery in a production environment. " +
            "Configure a secure key via HmacCursorEncoder to enable true HMAC-SHA256 signing: " +
            "services.AddPagination(o => o.Cursor.Encoder = new HmacCursorEncoder(secretKey));");
    private readonly ICursorEncoder? _cursorEncoder;
    private readonly IHostEnvironment? _hostEnvironment;
    private readonly PaginationCoreOptions? _coreOptions;
    private readonly ILoggerFactory? _loggerFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="PaginationStartupSecurityWarning"/> class.
    /// </summary>
    public PaginationStartupSecurityWarning(
        ICursorEncoder? cursorEncoder,
        IHostEnvironment? hostEnvironment,
        PaginationCoreOptions? coreOptions,
        ILoggerFactory? loggerFactory)
    {
        _cursorEncoder = cursorEncoder;
        _hostEnvironment = hostEnvironment;
        _coreOptions = coreOptions;
        _loggerFactory = loggerFactory;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_cursorEncoder is not HmacCursorEncoder { IsDevelopmentDefault: true })
        {
            return Task.CompletedTask;
        }

        if (_hostEnvironment?.IsProduction() == true && _coreOptions?.AllowDevelopmentDefaultInProduction != true)
        {
            throw new InvalidOperationException(
                "[EricksonLopez.Pagination] SECURITY: HmacCursorEncoder.DevelopmentDefault cannot be used in Production. " +
                "Configure a cryptographic secret key via HmacCursorEncoder in AddPagination(), or explicitly opt in via " +
                "PaginationCoreOptions.AllowDevelopmentDefaultInProduction = true (unsafe).");
        }

        var logger = _loggerFactory?.CreateLogger("EricksonLopez.Pagination.Security");
        if (logger is not null)
        {
            LogDevelopmentDefaultWarning(logger, null);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}




