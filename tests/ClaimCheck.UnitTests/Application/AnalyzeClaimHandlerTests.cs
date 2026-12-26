using ClaimCheck.Application.Claims;
using ClaimCheck.Domain.Claims;
using Moq;

namespace ClaimCheck.UnitTests.Application;

public class AnalyzeClaimHandlerTests
{
  private readonly Mock<IClaudeClient> _claudeClient = new();
  private readonly Mock<IClaimRepository> _repository = new();
  private readonly AnalyzeClaimHandler _handler;

  private static readonly ClaimAnalysisResult SampleResult = new()
  {
    Techniques = ["bandwagon"],
    CounterArguments = ["Popularity is not evidence."],
    TruthfulnessScore = 4,
    Explanation = "Relies on social proof rather than evidence."
  };

  public AnalyzeClaimHandlerTests()
  {
    _claudeClient
      .Setup(c => c.AnalyzeAsync(It.IsAny<ClaimText>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(SampleResult);

    _handler = new AnalyzeClaimHandler(_claudeClient.Object, _repository.Object);
  }

  [Fact]
  public async Task HandleAsync_ReturnsResultFromClaude()
  {
    var result = await _handler.HandleAsync(new AnalyzeClaimCommand("Everyone agrees", "user-1"));

    Assert.Same(SampleResult, result);
  }

  [Fact]
  public async Task HandleAsync_SendsTrimmedClaimToClaude()
  {
    await _handler.HandleAsync(new AnalyzeClaimCommand("  Everyone agrees  ", "user-1"));

    _claudeClient.Verify(
      c => c.AnalyzeAsync(It.Is<ClaimText>(t => t.Value == "Everyone agrees"), It.IsAny<CancellationToken>()),
      Times.Once);
  }

  [Fact]
  public async Task HandleAsync_SavesAnalysisForUser()
  {
    ClaimAnalysis? saved = null;
    _repository
      .Setup(r => r.SaveAsync(It.IsAny<ClaimAnalysis>(), It.IsAny<CancellationToken>()))
      .Callback<ClaimAnalysis, CancellationToken>((a, _) => saved = a);

    await _handler.HandleAsync(new AnalyzeClaimCommand("  Everyone agrees  ", "user-1"));

    Assert.NotNull(saved);
    Assert.Equal("Everyone agrees", saved.ClaimText);
    Assert.Equal("user-1", saved.UserId);
    Assert.Same(SampleResult, saved.Result);
  }

  [Fact]
  public async Task HandleAsync_PassesCancellationTokenThrough()
  {
    using var cts = new CancellationTokenSource();

    await _handler.HandleAsync(new AnalyzeClaimCommand("Claim", "user-1"), cts.Token);

    _claudeClient.Verify(c => c.AnalyzeAsync(It.IsAny<ClaimText>(), cts.Token), Times.Once);
    _repository.Verify(r => r.SaveAsync(It.IsAny<ClaimAnalysis>(), cts.Token), Times.Once);
  }

  [Fact]
  public async Task HandleAsync_WithEmptyClaim_ThrowsWithoutCallingDependencies()
  {
    await Assert.ThrowsAsync<ClaimValidationException>(
      () => _handler.HandleAsync(new AnalyzeClaimCommand("   ", "user-1")));

    _claudeClient.VerifyNoOtherCalls();
    _repository.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task HandleAsync_WhenClaudeFails_DoesNotSave()
  {
    _claudeClient
      .Setup(c => c.AnalyzeAsync(It.IsAny<ClaimText>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ClaimAnalysisException(ClaimAnalysisFailure.Unavailable, "Upstream error"));

    await Assert.ThrowsAsync<ClaimAnalysisException>(
      () => _handler.HandleAsync(new AnalyzeClaimCommand("Claim", "user-1")));

    _repository.VerifyNoOtherCalls();
  }
}
