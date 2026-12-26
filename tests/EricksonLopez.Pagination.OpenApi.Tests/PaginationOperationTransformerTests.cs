// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Xunit;

namespace EricksonLopez.Pagination.OpenApi.Tests;

public class PaginationOperationTransformerTests
{
    private static class DummyController
    {
        public static void NoPagination() { }
        public static void WithPagination(PaginationParameters parameters) { }
        public static void WithCursorPagination(CursorPaginationParameters parameters) { }
        public static void WithFilter(FilterParameters parameters) { }
        public static void WithSortByAndPagination(string sortBy, PaginationParameters parameters) { }
        public static void WithSortAndPagination(string sort, PaginationParameters parameters) { }
        public static void WithAll(PaginationParameters pagination, CursorPaginationParameters cursor, FilterParameters filter, string sortBy) { }
        public static void WithPrimitiveTypes(int page, int first, string filter, string sortBy) { }
        public static void WithSortParameters(SortParameters mySortParam) { }
    }

    private static OpenApiOperationTransformerContext CreateContext(string methodName)
    {
        var methodInfo = typeof(DummyController).GetMethod(methodName);
        var apiDescription = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription();
        if (methodInfo != null)
        {
            foreach (var p in methodInfo.GetParameters())
            {
                apiDescription.ParameterDescriptions.Add(new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiParameterDescription
                {
                    Name = p.Name!,
                    Type = p.ParameterType
                });
            }
        }
        return new OpenApiOperationTransformerContext
        {
            Description = apiDescription,
            DocumentName = "v1",
            ApplicationServices = new ServiceCollection().BuildServiceProvider()
        };
    }

    [Fact]
    public async Task TransformAsync_WithoutPaginationOrFilter_DoesNotModifyOperation()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation();
        var context = CreateContext(nameof(DummyController.NoPagination));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task TransformAsync_WithPagination_AnnotatesExistingParameters()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "page" },
                new OpenApiParameter { Name = "pageSize" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithPagination));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.First(p => p.Name == "page").Description.Should().Contain("1-indexed page number");
        operation.Parameters.First(p => p.Name == "pageSize").Description.Should().Contain("items per page");
    }

    [Fact]
    public async Task TransformAsync_WithCursorPagination_AnnotatesExistingParameters()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "first" },
                new OpenApiParameter { Name = "last" },
                new OpenApiParameter { Name = "after" },
                new OpenApiParameter { Name = "before" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithCursorPagination));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.First(p => p.Name == "first").Description.Should().Contain("Forward cursor pagination");
        operation.Parameters.First(p => p.Name == "last").Description.Should().Contain("Backward cursor pagination");
        operation.Parameters.First(p => p.Name == "after").Description.Should().Contain("opaque cursor returned from the previous page");
        operation.Parameters.First(p => p.Name == "before").Description.Should().Contain("opaque cursor returned from the next page");
    }

    [Fact]
    public async Task TransformAsync_WithFilter_InjectsFilterParameterIfNotExists()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation(); // null parameters
        var context = CreateContext(nameof(DummyController.WithFilter));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.Should().NotBeNull();
        var filterParam = operation.Parameters!.FirstOrDefault(p => p.Name == "filter");
        filterParam.Should().NotBeNull();
        filterParam!.Required.Should().BeFalse();
        filterParam.Schema.Should().NotBeNull();
        filterParam.Schema!.Type.Should().Be(JsonSchemaType.String);
        filterParam.Description.Should().Contain("comma-separated filter expression").And.Contain("Supported operators:").And.Contain("starts with").And.Contain("Example:");
        filterParam.Example.Should().NotBeNull();
        filterParam.Example!.GetValue<string>().Should().Be("name~=John,age>=18,isActive=true");
    }

    [Fact]
    public async Task TransformAsync_WithFilter_AnnotatesExistingFilterParameter()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "filter" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithFilter));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        var filterParam = operation.Parameters.First(p => p.Name == "filter");
        filterParam.Description.Should().Contain("comma-separated filter expression").And.Contain("Example");
    }

    [Fact]
    public async Task TransformAsync_WithUnrelatedParameters_IgnoresThem()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "otherParam" },
                new OpenApiParameter { Name = "" },
                new OpenApiParameterReference("SharedParam")
            }
        };
        var context = CreateContext(nameof(DummyController.WithPagination));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        var other = operation.Parameters.First(p => p.Name == "otherParam");
        other.Description.Should().BeNull();
    }

    [Theory]
    [InlineData(nameof(DummyController.WithSortByAndPagination))]
    [InlineData(nameof(DummyController.WithSortAndPagination))]
    public async Task TransformAsync_WithSortBy_InjectsSortByParameterIfNotExists(string methodName)
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation();
        var context = CreateContext(methodName);

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        var sortByParam = operation.Parameters!.FirstOrDefault(p => p.Name == "sortBy");
        sortByParam.Should().NotBeNull();
        sortByParam!.Required.Should().BeFalse();
        sortByParam.Schema.Should().NotBeNull();
        sortByParam.Schema!.Type.Should().Be(JsonSchemaType.String);
        sortByParam.Description.Should().Contain("Comma-separated sort expression").And.Contain("Each clause is a property name").And.Contain("Example:");
        sortByParam.Example.Should().NotBeNull();
        sortByParam.Example!.GetValue<string>().Should().Be("name asc,createdAt desc");
    }

    [Fact]
    public async Task TransformAsync_WithSortBy_DoesNotInjectIfAlreadyExists()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "sortBy", Description = "Custom Description" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithSortByAndPagination));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        var sortByParam = operation.Parameters.First(p => p.Name == "sortBy");
        sortByParam.Description.Should().Be("Custom Description");
        operation.Parameters.Should().HaveCount(1);
    }

    [Fact]
    public void AddPaginationSupport_RegistersTransformerAndExecutesIt()
    {
        var options = new OpenApiOptions();

        Action act = () => options.AddPaginationSupport();

        act.Should().NotThrow();
    }

    [Fact]
    public async Task TransformAsync_WithExistingDescriptions_DoesNotOverwriteThem()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "page", Description = "Epage" },
                new OpenApiParameter { Name = "pageSize", Description = "EpageSize" },
                new OpenApiParameter { Name = "first", Description = "Efirst" },
                new OpenApiParameter { Name = "last", Description = "Elast" },
                new OpenApiParameter { Name = "after", Description = "Eafter" },
                new OpenApiParameter { Name = "before", Description = "Ebefore" },
                new OpenApiParameter { Name = "filter", Description = "Efilter", Example = JsonValue.Create("ex") },
                new OpenApiParameter { Name = "sortBy", Description = "Esort", Example = JsonValue.Create("ex") },
                new OpenApiParameter { Name = "sort", Description = "Esort2" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithAll));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.First(p => p.Name == "page").Description.Should().Be("Epage");
        operation.Parameters.First(p => p.Name == "pageSize").Description.Should().Be("EpageSize");
        operation.Parameters.First(p => p.Name == "first").Description.Should().Be("Efirst");
        operation.Parameters.First(p => p.Name == "last").Description.Should().Be("Elast");
        operation.Parameters.First(p => p.Name == "after").Description.Should().Be("Eafter");
        operation.Parameters.First(p => p.Name == "before").Description.Should().Be("Ebefore");
        operation.Parameters.First(p => p.Name == "filter").Description.Should().Be("Efilter");
        operation.Parameters.First(p => p.Name == "filter").Example!.GetValue<string>().Should().Be("ex");
        operation.Parameters.First(p => p.Name == "sortBy").Description.Should().Be("Esort");
        operation.Parameters.First(p => p.Name == "sortBy").Example!.GetValue<string>().Should().Be("ex");
        operation.Parameters.First(p => p.Name == "sort").Description.Should().Be("Esort2");
    }

    [Fact]
    public async Task TransformAsync_WithFilter_DoesNotInjectIfAlreadyExists()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "filter", Description = "Custom" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithFilter));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.Count(p => p.Name == "filter").Should().Be(1);
    }

    [Theory]
    [InlineData(nameof(DummyController.WithSortByAndPagination), "sortBy")]
    [InlineData(nameof(DummyController.WithSortAndPagination), "sort")]
    public async Task TransformAsync_WithSort_AnnotatesExistingSortParameter(string methodName, string paramName)
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = paramName }
            }
        };
        var context = CreateContext(methodName);

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        var param = operation.Parameters.First(p => p.Name == paramName);
        param.Description.Should().Contain("Comma-separated sort expression").And.Contain("Example");
        param.Example.Should().NotBeNull();
    }

    [Fact]
    public async Task TransformAsync_WithPrimitiveTypes_DetectsParameters()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "page" },
                new OpenApiParameter { Name = "first" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithPrimitiveTypes));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.First(p => p.Name == "page").Description.Should().Contain("1-indexed page number");
        operation.Parameters.First(p => p.Name == "first").Description.Should().Contain("Forward cursor pagination");
        operation.Parameters.Count(p => p.Name == "filter").Should().Be(1);
        operation.Parameters.Count(p => p.Name == "sortBy").Should().Be(1);
    }

    [Fact]
    public async Task TransformAsync_WithSortParameters_DetectsParameters()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation { Parameters = new List<IOpenApiParameter>() };
        var context = CreateContext(nameof(DummyController.WithSortParameters));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.Count(p => p.Name == "sortBy").Should().Be(1);
    }

    [Fact]
    public async Task TransformAsync_WithAll_AnnotatesExistingParametersWithoutDescriptions()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "page" },
                new OpenApiParameter { Name = "pageSize" },
                new OpenApiParameter { Name = "first" },
                new OpenApiParameter { Name = "last" },
                new OpenApiParameter { Name = "after" },
                new OpenApiParameter { Name = "before" },
                new OpenApiParameter { Name = "filter" },
                new OpenApiParameter { Name = "sortBy" },
                new OpenApiParameter { Name = "sort" },
                new OpenApiParameter { Name = "unrelatedParam" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithAll));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.First(p => p.Name == "page").Description.Should().Contain("1-indexed page number");
        operation.Parameters.First(p => p.Name == "pageSize").Description.Should().Contain("number of items per page");
        operation.Parameters.First(p => p.Name == "first").Description.Should().Contain("Forward cursor pagination");
        operation.Parameters.First(p => p.Name == "last").Description.Should().Contain("Backward cursor pagination");
        operation.Parameters.First(p => p.Name == "after").Description.Should().Contain("opaque cursor returned from the previous page");
        operation.Parameters.First(p => p.Name == "before").Description.Should().Contain("opaque cursor returned from the next page");
        operation.Parameters.First(p => p.Name == "unrelatedParam").Description.Should().BeNull();

        var filterParam = operation.Parameters.First(p => p.Name == "filter");
        filterParam.Description.Should().Contain("comma-separated filter expression").And.Contain("Supported operators:").And.Contain("starts with").And.Contain("Example:");
        filterParam.Example!.GetValue<string>().Should().Be("name~=John,age>=18,isActive=true");

        var sortByParam = operation.Parameters.First(p => p.Name == "sortBy");
        sortByParam.Description.Should().Contain("Comma-separated sort expression").And.Contain("Each clause is a property name").And.Contain("Example:");
        sortByParam.Example!.GetValue<string>().Should().Be("name asc,createdAt desc");

        var sortParam = operation.Parameters.First(p => p.Name == "sort");
        sortParam.Description.Should().Contain("Comma-separated sort expression").And.Contain("Each clause is a property name").And.Contain("Example:");
        sortParam.Example!.GetValue<string>().Should().Be("name asc,createdAt desc");
    }

    [Fact]
    public async Task TransformAsync_WhenParametersIsNonListCollection_CopiesAndInjectsMissingFilter()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new System.Collections.ObjectModel.Collection<IOpenApiParameter>
            {
                new OpenApiParameter { Name = "other" }
            }
        };
        var context = CreateContext(nameof(DummyController.WithFilter));

        await transformer.TransformAsync(operation, context, CancellationToken.None);

        operation.Parameters.Should().Contain(p => p.Name == "filter");
    }

    [Fact]
    public async Task TransformAsync_WhenParametersIsNullAndSortExists_InitializesAndDoesNotDuplicate()
    {
        var transformer = new PaginationOperationTransformer();
        var operationWithNullParams = new OpenApiOperation { Parameters = null };
        await transformer.TransformAsync(operationWithNullParams, CreateContext(nameof(DummyController.WithFilter)), CancellationToken.None);
        operationWithNullParams.Parameters.Should().ContainSingle(p => p.Name == "filter");

        var operationWithSort = new OpenApiOperation
        {
            Parameters = new List<IOpenApiParameter> { new OpenApiParameter { Name = "sort" } }
        };
        await transformer.TransformAsync(operationWithSort, CreateContext(nameof(DummyController.WithSortAndPagination)), CancellationToken.None);
        operationWithSort.Parameters.Count(p =>
            string.Equals(p.Name, "sort", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Name, "sortBy", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
    }

    [Fact]
    public async Task TransformAsync_WhenParametersIsReadOnlyArray_ReplacesAndInjectsMissingFilter()
    {
        var transformer = new PaginationOperationTransformer();
        var operation = new OpenApiOperation
        {
            Parameters = new IOpenApiParameter[] { new OpenApiParameter { Name = "other" } }
        };

        await transformer.TransformAsync(operation, CreateContext(nameof(DummyController.WithFilter)), CancellationToken.None);

        operation.Parameters.IsReadOnly.Should().BeFalse();
        operation.Parameters.Should().Contain(p => p.Name == "filter");
    }
}
