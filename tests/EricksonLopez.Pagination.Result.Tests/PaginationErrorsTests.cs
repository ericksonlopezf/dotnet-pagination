// Copyright © Erickson Lopez. MIT License.
using AwesomeAssertions;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Result;
using Xunit;

namespace EricksonLopez.Pagination.Result.Tests;

/// <summary>
/// Verifies the structural invariants, error codes, descriptions, and error types
/// of standard errors declared in <see cref="PaginationErrors"/>.
/// </summary>
public sealed class PaginationErrorsTests
{
    [Fact]
    public void InvalidCursor_ShouldHave_ExpectedProperties()
    {
        // Assert
        PaginationErrors.InvalidCursor.Should().NotBeNull();
        PaginationErrors.InvalidCursor.Code.Should().Be("Pagination.InvalidCursor");
        PaginationErrors.InvalidCursor.Description.Should().Be("The provided pagination cursor is invalid or malformed.");
        PaginationErrors.InvalidCursor.Type.Should().Be(ErrorType.Validation);
        PaginationErrors.InvalidCursor.Code.Should().NotBeNullOrWhiteSpace();
        PaginationErrors.InvalidCursor.Description.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void ExpiredCursor_ShouldHave_ExpectedProperties()
    {
        // Assert
        PaginationErrors.ExpiredCursor.Should().NotBeNull();
        PaginationErrors.ExpiredCursor.Code.Should().Be("Pagination.ExpiredCursor");
        PaginationErrors.ExpiredCursor.Description.Should().Be("The provided pagination cursor has expired.");
        PaginationErrors.ExpiredCursor.Type.Should().Be(ErrorType.Validation);
        PaginationErrors.ExpiredCursor.Code.Should().NotBeNullOrWhiteSpace();
        PaginationErrors.ExpiredCursor.Description.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void ReplayedCursor_ShouldHave_ExpectedProperties()
    {
        // Assert
        PaginationErrors.ReplayedCursor.Should().NotBeNull();
        PaginationErrors.ReplayedCursor.Code.Should().Be("Pagination.ReplayedCursor");
        PaginationErrors.ReplayedCursor.Description.Should().Be("The provided pagination cursor has already been used and cannot be replayed.");
        PaginationErrors.ReplayedCursor.Type.Should().Be(ErrorType.Validation);
        PaginationErrors.ReplayedCursor.Code.Should().NotBeNullOrWhiteSpace();
        PaginationErrors.ReplayedCursor.Description.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void StandardErrors_ShouldBeDistinct_And_MutuallyExclusive()
    {
        // Assert distinct codes
        PaginationErrors.InvalidCursor.Code.Should().NotBe(PaginationErrors.ExpiredCursor.Code);
        PaginationErrors.InvalidCursor.Code.Should().NotBe(PaginationErrors.ReplayedCursor.Code);
        PaginationErrors.ExpiredCursor.Code.Should().NotBe(PaginationErrors.ReplayedCursor.Code);

        // Assert distinct descriptions
        PaginationErrors.InvalidCursor.Description.Should().NotBe(PaginationErrors.ExpiredCursor.Description);
        PaginationErrors.InvalidCursor.Description.Should().NotBe(PaginationErrors.ReplayedCursor.Description);
        PaginationErrors.ExpiredCursor.Description.Should().NotBe(PaginationErrors.ReplayedCursor.Description);
    }

    [Fact]
    public void StandardErrors_AreSentinelWithoutAmbientTraceId()
    {
        using var activity = new System.Diagnostics.Activity("test-span").Start();

        PaginationErrors.InvalidCursor.Metadata.Should().NotContainKey("TraceId");
        PaginationErrors.ExpiredCursor.Metadata.Should().NotContainKey("TraceId");
        PaginationErrors.ReplayedCursor.Metadata.Should().NotContainKey("TraceId");
        System.Diagnostics.Activity.Current.Should().BeSameAs(activity);
    }

    [Fact]
    public void CreateSentinelValidationError_WhenActivityIsActive_PreservesAmbientActivityAndOmitsTraceId()
    {
        using var activity = new System.Diagnostics.Activity("test-span").Start();

        var error = PaginationErrors.CreateSentinelValidationError("Pagination.SentinelTest", "Test message.");

        error.Code.Should().Be("Pagination.SentinelTest");
        error.Description.Should().Be("Test message.");
        error.Type.Should().Be(ErrorType.Validation);
        error.Metadata.Should().NotContainKey("TraceId");
        System.Diagnostics.Activity.Current.Should().BeSameAs(activity);
    }
}
