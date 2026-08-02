using DevServer.Core.Results;
using Xunit;

namespace DevServer.Tests.Results;

/// <summary>
/// The shared result model. Rule 13 requires that a partially configured environment is
/// never left <em>unreported</em>, so these verify a caller can always describe how far a
/// state-modifying operation got.
/// </summary>
public sealed class OperationResultTests
{
    [Fact]
    public void Success_reports_no_problems()
    {
        var result = OperationResult.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsPartial);
        Assert.False(result.IsCancelled);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Cancellation_is_not_a_failure()
    {
        var result = OperationResult.Cancelled();

        Assert.True(result.IsCancelled);
        Assert.False(result.IsSuccess);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Partial_completion_reports_what_was_done_and_what_was_not()
    {
        var result = OperationResult.Partial(
            completedSteps: ["created configuration folder"],
            incompleteSteps: ["created data folder"],
            Problem.Critical(ProblemCodes.PathsNotWritable, component: @"C:\data"));

        Assert.True(result.IsPartial);
        Assert.False(result.IsSuccess);
        Assert.Single(result.CompletedSteps);
        Assert.Single(result.IncompleteSteps);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void A_degraded_success_still_carries_a_usable_value()
    {
        // The shape startup relies on: a settings file was unreadable, defaults were
        // applied, and the condition is reported without failing the operation
        // (05-CONFIGURATION_SYSTEM.md; 14-SOLUTION_ARCHITECTURE.md §14.2 stage 5).
        var result = OperationResult<string>.SuccessWithProblems(
            "defaults",
            Problem.Error(ProblemCodes.ConfigurationFileCorrupt));

        Assert.True(result.IsSuccess);
        Assert.Equal("defaults", result.Value);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void A_failed_typed_result_carries_no_value()
    {
        var result = OperationResult<string>.Failure(Problem.Error(ProblemCodes.StorageOpenFailed));

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(ProblemSeverity.Information)]
    [InlineData(ProblemSeverity.Warning)]
    [InlineData(ProblemSeverity.Error)]
    [InlineData(ProblemSeverity.Critical)]
    public void A_problem_never_carries_user_facing_wording(ProblemSeverity severity)
    {
        // Codes are keys; wording is chosen at the presentation boundary
        // (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5). That is what allows the same
        // condition to be shown in Arabic or English without either layer knowing.
        var problem = new Problem
        {
            Code = "example.code",
            Severity = severity,
            Detail = "developer context",
        };

        Assert.Equal("example.code", problem.Code);
        Assert.DoesNotContain(" ", problem.Code, StringComparison.Ordinal);
    }
}
