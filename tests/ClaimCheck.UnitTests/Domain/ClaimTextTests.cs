using ClaimCheck.Domain.Claims;

namespace ClaimCheck.UnitTests.Domain;

public class ClaimTextTests
{
  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("\t\n")]
  public void Create_WithEmptyOrWhitespace_Throws(string? value)
  {
    var ex = Assert.Throws<ClaimValidationException>(() => ClaimText.Create(value!));

    Assert.Equal("Claim text is required.", ex.Message);
  }

  [Fact]
  public void Create_AtMaxLength_Succeeds()
  {
    var claim = ClaimText.Create(new string('a', ClaimText.MaxLength));

    Assert.Equal(ClaimText.MaxLength, claim.Value.Length);
  }

  [Fact]
  public void Create_OverMaxLength_Throws()
  {
    var ex = Assert.Throws<ClaimValidationException>(
      () => ClaimText.Create(new string('a', ClaimText.MaxLength + 1)));

    Assert.Contains($"at most {ClaimText.MaxLength} characters", ex.Message);
  }

  [Fact]
  public void Create_IgnoresSurroundingWhitespaceForMaxLength()
  {
    var claim = ClaimText.Create($"  {new string('a', ClaimText.MaxLength)}  ");

    Assert.Equal(ClaimText.MaxLength, claim.Value.Length);
  }

  [Fact]
  public void Create_TrimsSurroundingWhitespace()
  {
    var claim = ClaimText.Create("  Vaccines cause autism.  ");

    Assert.Equal("Vaccines cause autism.", claim.Value);
  }

  [Fact]
  public void Create_KeepsInnerWhitespace()
  {
    var claim = ClaimText.Create("The moon  landing was faked");

    Assert.Equal("The moon  landing was faked", claim.Value);
  }
}
