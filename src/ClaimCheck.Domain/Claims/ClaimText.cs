namespace ClaimCheck.Domain.Claims;

public sealed class ClaimText
{
  // Long enough for a paragraph-length talking point, short enough to keep each Claude call cheap
  public const int MaxLength = 1000;

  public string Value { get; }

  private ClaimText(string value) => Value = value;

  public static ClaimText Create(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
      throw new ClaimValidationException("Claim text is required.");

    var trimmed = value.Trim();
    if (trimmed.Length > MaxLength)
      throw new ClaimValidationException($"Claim text can be at most {MaxLength} characters long.");

    return new ClaimText(trimmed);
  }
}
