// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationServiceCollectionExtensionsTests
{
    [Fact]
    public void AddPagination_RegistersServicesCorrectly()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();

        services.AddPagination(options =>
        {
            options.DefaultPageSize = 25;
            options.MaxPageSize = 250;
        });

        var provider = services.BuildServiceProvider();

        // Check options
        var options = provider.GetRequiredService<IOptions<PaginationCoreOptions>>().Value;
        options.DefaultPageSize.Should().Be(25);
        options.MaxPageSize.Should().Be(250);

        // Check encoder
        var encoder = provider.GetRequiredService<ICursorEncoder>();
        encoder.Should().BeOfType<HmacCursorEncoder>();

        // Check MVC options binder provider
        var mvcOptions = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        var binderProvider = mvcOptions.ModelBinderProviders.FirstOrDefault(p => p is PaginationParametersModelBinderProvider);
        binderProvider.Should().NotBeNull();
    }

    [Fact]
    public void AddPagination_RegistersValidateOnStart()
    {
        var services = new ServiceCollection();

        services.AddPagination(options =>
        {
            options.DefaultPageSize = -1; // Invalid!
        });

        // 1. Verify PaginationCoreOptionsValidator is registered
        services.Should().ContainSingle(s =>
            s.ServiceType == typeof(Microsoft.Extensions.Options.IValidateOptions<PaginationCoreOptions>) &&
            s.ImplementationType == typeof(PaginationCoreOptionsValidator));

        // 2. Verify ValidateOnStart is registered (it adds an IHostedService for validation, or IStartupValidator)
        // Since .NET uses an internal OptionsValidationHostedService or IStartupValidator, we just assert that
        // at least one IHostedService or IStartupValidator was added by this call.
        services.Should().Contain(s =>
            s.ServiceType.Name == "IHostedService" || s.ServiceType.Name == "IStartupValidator");

        var provider = services.BuildServiceProvider();
        Action act = () => _ = provider.GetRequiredService<IOptions<PaginationCoreOptions>>().Value;
        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void AddPaginationCursorEncoder_RegistersOnlyEncoder()
    {
        var services = new ServiceCollection();

        services.AddPaginationCursorEncoder();

        var provider = services.BuildServiceProvider();

        // Check encoder
        var encoder = provider.GetRequiredService<ICursorEncoder>();
        encoder.Should().BeOfType<HmacCursorEncoder>();

        // Options should not be configured explicitly by this method (it won't throw because Options uses open generics, but it will have default ctor values)
        var options = provider.GetService<IOptions<PaginationCoreOptions>>();
        options.Should().BeNull();

        // No MVC options configured
        var mvcOptions = provider.GetService<IOptions<MvcOptions>>();
        mvcOptions.Should().BeNull();
    }

    [Fact]
    public void AddPagination_WithNegativeBinderIndex_AddsToEnd()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();

        services.AddPagination(configure: null, configureAspNetCore: options =>
        {
            options.ModelBinderProviderInsertIndex = -1;
        });

        var provider = services.BuildServiceProvider();
        var mvcOptions = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        var binderProvider = mvcOptions.ModelBinderProviders.LastOrDefault(p => p is PaginationParametersModelBinderProvider);
        binderProvider.Should().NotBeNull();
    }

    [Fact]
    public void AddPagination_WithSecureEncoder_DoesNotRegisterWarningService()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();

        services.AddPagination(options =>
        {
            options.Cursor.Encoder = new HmacCursorEncoder("supersecretkey_with_at_least_32_bytes_of_entropy");
        });

        var provider = services.BuildServiceProvider();
        var hostedServices = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        hostedServices.Should().NotContain(s => s.GetType().Name == "PaginationStartupSecurityWarning");
    }

    [Fact]
    public void AddPagination_ResolvesDefaultFactories()
    {
        var services = new ServiceCollection();
        services.AddPagination();

        var provider = services.BuildServiceProvider();
        var pagedListFactory = provider.GetRequiredService<IPagedListFactory>();
        var cursorPagedListFactory = provider.GetRequiredService<ICursorPagedListFactory>();

        pagedListFactory.Should().BeSameAs(DefaultPagedListFactory.Instance);
        cursorPagedListFactory.Should().BeSameAs(DefaultPagedListFactory.Instance);

        var hostedServices = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        hostedServices.Should().Contain(s => s.GetType().Name == "PaginationStartupSecurityWarning");
    }

    [Fact]
    public void AddPagination_WithOutOfBoundsBinderIndex_AppendsToEnd()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();

        services.AddPagination(configureAspNetCore: options =>
        {
            options.ModelBinderProviderInsertIndex = 999;
        });

        var provider = services.BuildServiceProvider();
        var mvcOptions = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        var last = mvcOptions.ModelBinderProviders.Last();
        last.Should().BeOfType<PaginationParametersModelBinderProvider>();
    }

    [Fact]
    public void AddPagination_WithSpecificBinderIndex_InsertsAtCorrectPosition()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();

        services.AddPagination(configureAspNetCore: options =>
        {
            options.ModelBinderProviderInsertIndex = 0;
        });

        var provider = services.BuildServiceProvider();
        var mvcOptions = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        mvcOptions.ModelBinderProviders[0].Should().BeOfType<PaginationParametersModelBinderProvider>();
    }

    private sealed class FakeHostEnvironment(string environmentName) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "TestApp";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public void AddPagination_AndAddPaginationCursorEncoder_NullServices_ThrowArgumentNullException()
    {
        IServiceCollection nullServices = null!;
        Action actAddPagination = () => nullServices.AddPagination();
        actAddPagination.Should().Throw<ArgumentNullException>().WithParameterName("services");

        Action actAddEncoder = () => nullServices.AddPaginationCursorEncoder();
        actAddEncoder.Should().Throw<ArgumentNullException>().WithParameterName("services");
    }

    [Fact]
    public void AddPagination_ConfigureAspNetCore_AndBinderIndexBoundaries_AreApplied()
    {
        var services = new ServiceCollection();
        services.AddMvcCore();
        int initialCount = services.BuildServiceProvider().GetRequiredService<IOptions<MvcOptions>>().Value.ModelBinderProviders.Count;

        services.AddPagination(
            configureAspNetCore: options =>
            {
                options.ClampPageSizeToMax = true;
                options.ModelBinderProviderInsertIndex = initialCount;
            });

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<PaginationAspNetCoreOptions>>().Value.ClampPageSizeToMax.Should().BeTrue();
        var mvcOptions = provider.GetRequiredService<IOptions<MvcOptions>>().Value;
        mvcOptions.ModelBinderProviders.Last().Should().BeOfType<PaginationParametersModelBinderProvider>();

        var middleServices = new ServiceCollection();
        middleServices.AddMvcCore();
        middleServices.AddPagination(configureAspNetCore: o => o.ModelBinderProviderInsertIndex = 1);
        var middleMvc = middleServices.BuildServiceProvider().GetRequiredService<IOptions<MvcOptions>>().Value;
        middleMvc.ModelBinderProviders[1].Should().BeOfType<PaginationParametersModelBinderProvider>();
    }

    [Fact]
    public void AddPagination_PreRegisteredDevelopmentDefault_StillRegistersWarningServiceEvenWithCustomConfigure()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ICursorEncoder>(HmacCursorEncoder.DevelopmentDefault);
        services.AddPagination(options =>
        {
            options.Cursor.Encoder = new HmacCursorEncoder("supersecretkey_with_at_least_32_bytes_of_entropy");
        });

        var provider = services.BuildServiceProvider();
        var hostedServices = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        hostedServices.Should().Contain(s => s.GetType().Name == "PaginationStartupSecurityWarning");
    }

    [Fact]
    public async System.Threading.Tasks.Task AddPagination_InProductionWithDevelopmentDefault_FailsClosedOnStartup()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Production));
        services.AddPagination();

        var provider = services.BuildServiceProvider();
        var hostedServices = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        var securityService = hostedServices.Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");

        Func<System.Threading.Tasks.Task> act = () => securityService.StartAsync(System.Threading.CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*HmacCursorEncoder.DevelopmentDefault cannot be used in Production*PaginationCoreOptions.AllowDevelopmentDefaultInProduction = true*");
        await securityService.StopAsync(System.Threading.CancellationToken.None);
    }

    [Fact]
    public async System.Threading.Tasks.Task AddPagination_InProductionWithExplicitDevelopmentDefault_FailsClosedUnlessOptedIn()
    {
        var blockedServices = new ServiceCollection();
        blockedServices.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Production));
        blockedServices.AddPagination(o => o.Cursor.Encoder = HmacCursorEncoder.DevelopmentDefault);

        var blockedProvider = blockedServices.BuildServiceProvider();
        var blockedService = blockedProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");
        Func<System.Threading.Tasks.Task> act = () => blockedService.StartAsync(System.Threading.CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();

        var allowedServices = new ServiceCollection();
        allowedServices.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Production));
        allowedServices.AddLogging();
        allowedServices.AddPagination(o =>
        {
            o.Cursor.Encoder = HmacCursorEncoder.DevelopmentDefault;
            o.AllowDevelopmentDefaultInProduction = true;
        });

        var allowedProvider = allowedServices.BuildServiceProvider();
        var allowedService = allowedProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");
        await allowedService.StartAsync(System.Threading.CancellationToken.None);
    }

    [Fact]
    public async System.Threading.Tasks.Task AddPagination_InDevelopmentWithDevelopmentDefault_LogsSecurityWarning_AndNonDevEncoderDoesNotThrowOrLog()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var loggerFactory = Substitute.For<ILoggerFactory>();
        loggerFactory.CreateLogger("EricksonLopez.Pagination.Security").Returns(logger);

        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Development));
        services.AddSingleton(loggerFactory);
        services.AddPagination();

        var provider = services.BuildServiceProvider();
        var securityService = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");

        await securityService.StartAsync(System.Threading.CancellationToken.None);
        await securityService.StopAsync(System.Threading.CancellationToken.None);

        loggerFactory.Received(1).CreateLogger("EricksonLopez.Pagination.Security");
        logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Is<EventId>(e => e.Id == 1 && e.Name == "PaginationStartupSecurityWarning"),
            Arg.Is<object>(o =>
                o.ToString()!.Contains("fallback development HMAC key")
                && o.ToString()!.Contains("This key is hardcoded")
                && o.ToString()!.Contains("Configure a secure key via HmacCursorEncoder")
                && o.ToString()!.Contains("services.AddPagination(o => o.Cursor.Encoder")),
            null,
            Arg.Any<Func<object, Exception?, string>>());

        // Also cover missing IHostEnvironment/ILoggerFactory/IOptions and non-DevelopmentDefault encoder
        var bareServices = new ServiceCollection();
        bareServices.AddPaginationCursorEncoder();
        var bareService = bareServices.BuildServiceProvider().GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");
        await bareService.StartAsync(System.Threading.CancellationToken.None);

        var customEncoderServices = new ServiceCollection();
        customEncoderServices.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Production));
        customEncoderServices.AddSingleton<ICursorEncoder>(new HmacCursorEncoder("supersecretkey_with_at_least_32_bytes_of_entropy"));
        customEncoderServices.AddSingleton(loggerFactory);
        customEncoderServices.AddPaginationCursorEncoder();
        var customEncoderWarning = customEncoderServices.BuildServiceProvider().GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");
        await customEncoderWarning.StartAsync(System.Threading.CancellationToken.None);
    }

    [Fact]
    public async System.Threading.Tasks.Task AddPaginationCursorEncoder_InProduction_FailsClosedOnStartup()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeHostEnvironment(Microsoft.Extensions.Hosting.Environments.Production));
        services.AddPaginationCursorEncoder();

        var provider = services.BuildServiceProvider();
        var securityService = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Single(s => s.GetType().Name == "PaginationStartupSecurityWarning");

        Func<System.Threading.Tasks.Task> act = () => securityService.StartAsync(System.Threading.CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Configure a cryptographic secret key via HmacCursorEncoder*");
    }
}

