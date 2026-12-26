// Copyright © Erickson Lopez. MIT License.
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationCoreOptionsValidatorTests
{
    [Fact]
    public void Validate_WithValidOptions_ReturnsSuccess()
    {
        var validator = new PaginationCoreOptionsValidator();
        var options = new PaginationCoreOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 100
        };

        var result = validator.Validate(Options.DefaultName, options);

        result.Should().Be(ValidateOptionsResult.Success);
    }

    [Fact]
    public void Validate_WithInvalidDefaultPageSize_ReturnsFail()
    {
        var validator = new PaginationCoreOptionsValidator();
        var options = new PaginationCoreOptions
        {
            DefaultPageSize = 0,
            MaxPageSize = 100
        };

        var result = validator.Validate(Options.DefaultName, options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("DefaultPageSize");
    }

    [Fact]
    public void Validate_WithInvalidMaxPageSize_ReturnsFail()
    {
        var validator = new PaginationCoreOptionsValidator();
        var options = new PaginationCoreOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 0
        };

        var result = validator.Validate(Options.DefaultName, options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("MaxPageSize");
    }

    [Theory]
    // MaxPageSize: Range(1, 100_000)
    [InlineData(nameof(PaginationCoreOptions.MaxPageSize), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxPageSize), 100_000, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxPageSize), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxPageSize), 100_001, false)]
    // DefaultPageSize: Range(1, 10_000)
    [InlineData(nameof(PaginationCoreOptions.DefaultPageSize), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.DefaultPageSize), 10_000, true)]
    [InlineData(nameof(PaginationCoreOptions.DefaultPageSize), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.DefaultPageSize), 10_001, false)]
    // MaxPropertyDepth: Range(1, 20)
    [InlineData(nameof(PaginationCoreOptions.MaxPropertyDepth), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxPropertyDepth), 20, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxPropertyDepth), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxPropertyDepth), 21, false)]
    // MaxFilterComplexity: Range(1, 100)
    [InlineData(nameof(PaginationCoreOptions.MaxFilterComplexity), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterComplexity), 100, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterComplexity), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterComplexity), 101, false)]
    // MaxFilterStringLength: Range(1, 4096)
    [InlineData(nameof(PaginationCoreOptions.MaxFilterStringLength), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterStringLength), 4096, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterStringLength), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterStringLength), 4097, false)]
    // MaxFilterValueLength: Range(1, 2000)
    [InlineData(nameof(PaginationCoreOptions.MaxFilterValueLength), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterValueLength), 2000, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterValueLength), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxFilterValueLength), 2001, false)]
    // MaxSortStringLength: Range(1, 5000)
    [InlineData(nameof(PaginationCoreOptions.MaxSortStringLength), 1, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxSortStringLength), 5000, true)]
    [InlineData(nameof(PaginationCoreOptions.MaxSortStringLength), 0, false)]
    [InlineData(nameof(PaginationCoreOptions.MaxSortStringLength), 5001, false)]
    public void Validator_RangeAttributes_EnforcesExactBoundaries(string propertyName, int value, bool isValid)
    {
        var validator = new PaginationCoreOptionsValidator();
        var options = new PaginationCoreOptions
        {
            DefaultPageSize = 1,
            MaxPageSize = 100_000
        };
        typeof(PaginationCoreOptions).GetProperty(propertyName)!.SetValue(options, value);

        var result = validator.Validate(Options.DefaultName, options);

        if (isValid)
        {
            result.Succeeded.Should().BeTrue();
        }
        else
        {
            result.Failed.Should().BeTrue();
            result.FailureMessage.Should().Contain(propertyName);
        }
    }
}



