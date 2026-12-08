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
    var ex = Assert.Throws<ArgumentException>(() => ClaimText.Create(value!));

    Assert.Equal("value", ex.ParamName);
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
