using ClaimCheck.Domain.Claims;

namespace ClaimCheck.UnitTests.Domain;

public class ClaimAnalysisTests
{
  private static readonly ClaimAnalysisResult SampleResult = new()
  {
    Techniques = ["appeal to fear"],
    CounterArguments = ["Large studies found no link."],
    TruthfulnessScore = 2,
    Explanation = "The claim is not supported by evidence."
  };

  [Fact]
  public void Create_SetsAllProperties()
  {
    var before = DateTime.UtcNow;

    var analysis = ClaimAnalysis.Create("Some claim", SampleResult, "user-1");

    Assert.NotEqual(Guid.Empty, analysis.Id);
    Assert.Equal("Some claim", analysis.ClaimText);
    Assert.Same(SampleResult, analysis.Result);
    Assert.Equal("user-1", analysis.UserId);
    Assert.Equal(DateTimeKind.Utc, analysis.AnalyzedAt.Kind);
    Assert.InRange(analysis.AnalyzedAt, before, DateTime.UtcNow);
  }

  [Fact]
  public void Create_GeneratesUniqueIds()
  {
    var first = ClaimAnalysis.Create("Claim", SampleResult, "user-1");
    var second = ClaimAnalysis.Create("Claim", SampleResult, "user-1");

    Assert.NotEqual(first.Id, second.Id);
  }
}
