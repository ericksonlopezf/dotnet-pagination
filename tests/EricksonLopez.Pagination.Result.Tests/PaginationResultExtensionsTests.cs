// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Result;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Result.Tests;

public sealed class PaginationResultExtensionsTests
{
    [Fact]
    public async Task ExecuteResultAsync_WhenQueryIsNull_ThrowsArgumentNullException_WithCorrectParamName()
    {
        // Arrange
        Func<Task<string>> nullQuery = null!;

        // Act
        Func<Task> act = async () => await PaginationResultExtensions.ExecuteResultAsync(nullQuery);

        // Assert (Kills Mutant 7)
        var exception = await act.Should().ThrowAsync<ArgumentNullException>();
        exception.Which.ParamName.Should().Be("paginationQuery");
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenQuerySucceeds_InvokesQuery_And_ReturnsSuccessResultWithValue()
    {
        // Arrange
        const string expectedValue = "paged-data-sample";
        var queryInvoked = false;

        // Act (Kills Mutant 8)
        var result = await PaginationResultExtensions.ExecuteResultAsync(() =>
        {
            queryInvoked = true;
            return Task.FromResult(expectedValue);
        });

        // Assert
        queryInvoked.Should().BeTrue();
        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Value.Should().Be(expectedValue);
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenExpiredPaginationCursorExceptionThrown_ReturnsExpiredCursorFailure()
    {
        // Arrange
        var expiredAt = DateTimeOffset.UtcNow;
        var exception = new ExpiredPaginationCursorException("opaque-cursor", expiredAt);

        // Act (Kills Mutants 3 & 10)
        var result = await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(exception));

        // Assert
        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(PaginationErrors.ExpiredCursor);
        result.Error.Code.Should().Be("Pagination.ExpiredCursor");
        result.Error.Description.Should().Be("The provided pagination cursor has expired.");
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenReplayedPaginationCursorExceptionThrown_ReturnsReplayedCursorFailure()
    {
        // Arrange
        var exception = new ReplayedPaginationCursorException("opaque-cursor");

        // Act (Kills Mutants 4, 5 & 11)
        var result = await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(exception));

        // Assert
        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(PaginationErrors.ReplayedCursor);
        result.Error.Code.Should().Be("Pagination.ReplayedCursor");
        result.Error.Description.Should().Be("The provided pagination cursor has already been used and cannot be replayed.");
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenInvalidPaginationCursorExceptionThrown_ReturnsInvalidCursorFailure()
    {
        // Arrange
        var exception = new InvalidPaginationCursorException("Invalid cursor format", "malformed-cursor");

        // Act (Kills Mutants 0, 1 & 12)
        var result = await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(exception));

        // Assert
        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(PaginationErrors.InvalidCursor);
        result.Error.Code.Should().Be("Pagination.InvalidCursor");
        result.Error.Description.Should().Be("The provided pagination cursor is invalid or malformed.");
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenGenericExceptionThrown_ReturnsFailureResultWithError_And_Message()
    {
        // Arrange
        const string errorMessage = "Unexpected database connection failure";
        var exception = new InvalidOperationException(errorMessage);

        // Act (Kills Mutant 14)
        var result = await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(exception));

        // Assert
        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("Pagination.Error");
        result.Error.Code.Should().NotBeNullOrEmpty();
        result.Error.Description.Should().Be(errorMessage);
        result.Error.Type.Should().Be(ErrorType.Failure);
    }

    [Fact]
    public async Task ExecuteResultAsync_WhenTargetListIsPagedList_PreservesStrongTypingAndSuccessState()
    {
        // Arrange
        var pagedList = Substitute.For<IPagedList<string>>();
        pagedList.Count.Returns(2);
        pagedList.Page.Returns(1);
        pagedList.PageSize.Returns(10);

        // Act
        var result = await PaginationResultExtensions.ExecuteResultAsync<IPagedList<string>>(
            () => Task.FromResult(pagedList));

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Value.Should().BeSameAs(pagedList);
        result.Value.Count.Should().Be(2);
        result.Value.Page.Should().Be(1);
        result.Value.PageSize.Should().Be(10);
    }

    private sealed class FakeDbException(string message) : System.Data.Common.DbException(message);

    [Fact]
    public async Task ExecuteResultAsync_WhenCriticalOrCancellationOrDbExceptionThrown_PropagatesWithoutSwallowing()
    {
        Func<Task> actCanceled = async () => await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(new OperationCanceledException("cancelled")));
        await actCanceled.Should().ThrowAsync<OperationCanceledException>();

        Func<Task> actOom = async () => await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(new OutOfMemoryException("oom")));
        await actOom.Should().ThrowAsync<OutOfMemoryException>();

        Func<Task> actDb = async () => await PaginationResultExtensions.ExecuteResultAsync<string>(
            () => Task.FromException<string>(new FakeDbException("db connection lost")));
        await actDb.Should().ThrowAsync<System.Data.Common.DbException>();
    }
}
