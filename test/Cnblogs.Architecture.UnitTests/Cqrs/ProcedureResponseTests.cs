using System.Text.Json;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs;

public class ProcedureResponseTests
{
    private class FakeError : Enumeration
    {
        public static readonly FakeError Default = new(1, nameof(Default));

        public FakeError(int id, string name)
            : base(id, name)
        {
        }
    }

    [Fact]
    public void IsSuccess_FailedStep_False()
    {
        // Arrange
        var response = ProcedureResponse.Fail(CommandResponse<FakeError>.Fail(FakeError.Default), "step");

        // Act

        // Assert
        Assert.False(response.IsSuccess());
        Assert.Equal("step", response.FailedStep);
        Assert.Equal(FakeError.Default.Name, response.GetErrorMessage());
    }

    [Fact]
    public void IsSuccess_NoFailedStep_True()
    {
        // Arrange
        var withoutView = ProcedureResponse.Success();
        var withView = ProcedureResponse<string>.Success("view");

        // Act

        // Assert
        Assert.True(withoutView.IsSuccess());
        Assert.True(withView.IsSuccess());
        Assert.Null(withView.Failure);
    }

    [Fact]
    public void Success_WithoutView_ReturnsSuccessfulResponseOfOwnType()
    {
        // Arrange

        // Act
        var withoutView = ProcedureResponse.Success();
        ProcedureResponse withViewType = ProcedureResponse<string>.Success();

        // Assert
        Assert.True(withoutView.IsSuccess());
        Assert.Null(withoutView.Failure);
        Assert.True(withViewType.IsSuccess());
        Assert.IsType<ProcedureResponse<string>>(withViewType);
    }

    [Fact]
    public void IsSuccess_ValidationFailed_False()
    {
        // Arrange
        var response = new ProcedureResponse { IsValidationError = true, ErrorMessage = "invalid" };

        // Act

        // Assert
        Assert.False(response.IsSuccess());
        Assert.Equal("invalid", response.GetErrorMessage());
    }

    [Fact]
    public void Fail_WithView_FailureAndStepKept()
    {
        // Arrange
        var failedStep = CommandResponse<FakeError>.Fail(FakeError.Default);

        // Act
        var response = ProcedureResponse<string>.Fail(failedStep, "step");

        // Assert
        Assert.Same(failedStep, response.Failure);
        Assert.Equal("step", response.FailedStep);
        Assert.Null(response.Response);
    }

    [Fact]
    public void Serialize_FailedStep_FailureNotWritten()
    {
        // Arrange
        var response = ProcedureResponse<string>.Fail(CommandResponse<FakeError>.Fail(FakeError.Default), "step");

        // Act
        var json = JsonSerializer.Serialize(response);

        // Assert
        Assert.DoesNotContain("failure", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failedStep", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetResult_WithView_ReturnsView()
    {
        // Arrange
        IObjectResponse response = ProcedureResponse<string>.Success("view");

        // Act

        // Assert
        Assert.Equal("view", response.GetResult());
    }
}
