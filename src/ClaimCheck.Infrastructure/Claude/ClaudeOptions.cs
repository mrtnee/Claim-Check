namespace ClaimCheck.Infrastructure.Claude;

public sealed class ClaudeOptions
{
  public const string SectionName = "Anthropic";

  public string ApiKey { get; set; } = string.Empty;
  // Faster, cheaper alternative: "claude-haiku-5-5"
  public string Model { get; set; } = "claude-sonnet-5-6";

  // Thinking tokens count toward this limit, so leave headroom above the expected answer.
  public int MaxTokens { get; set; } = 4096;
}
