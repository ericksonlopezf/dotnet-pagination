// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Xunit;

namespace EricksonLopez.Pagination.OpenApi.Tests;

public class PaginationOpenApiOptionsExtensionsTests
{
    [Fact]
    public async Task AddPaginationSupport_RegistersAndExecutesTransformer()
    {
        var options = new OpenApiOptions();
        options.AddPaginationSupport();

        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var transformersObj = typeof(OpenApiOptions).GetField("OperationTransformers", flags)?.GetValue(options)
            ?? typeof(OpenApiOptions).GetProperty("OperationTransformers", flags)?.GetValue(options);
        var transformers = transformersObj as IList<IOpenApiOperationTransformer>;
        transformers.Should().NotBeNull();
        transformers!.Count.Should().BeGreaterThan(0);

        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>()
        };
        var context = new OpenApiOperationTransformerContext
        {
            DocumentName = "v1",
            Description = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription(),
            ApplicationServices = new ServiceCollection().BuildServiceProvider()
        };

        foreach (var transformer in transformers)
        {
            await transformer.TransformAsync(operation, context, CancellationToken.None);
        }
    }
}
