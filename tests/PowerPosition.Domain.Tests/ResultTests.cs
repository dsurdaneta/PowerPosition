using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Domain.Tests;

public sealed class ResultTests
{
    [Fact]
    public void Success_ReturnsValueWithoutError()
    {
        var result = Result<string, InvalidOperationException>.Success("completed");

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Value.ShouldBe("completed");
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Failure_ReturnsErrorWithoutValue()
    {
        var error = new InvalidOperationException("failed");

        var result = Result<string, InvalidOperationException>.Failure(error);

        result.IsSuccess.ShouldBeFalse();
        result.IsFailure.ShouldBeTrue();
        result.Value.ShouldBeNull();
        result.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void Success_RejectsNullValue()
    {
        Should.Throw<ArgumentNullException>(() =>
            Result<string, InvalidOperationException>.Success(null!));
    }

    [Fact]
    public void Failure_RejectsNullError()
    {
        Should.Throw<ArgumentNullException>(() =>
            Result<string, InvalidOperationException>.Failure(null!));
    }
}