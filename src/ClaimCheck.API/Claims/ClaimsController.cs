using System.Security.Claims;
using ClaimCheck.API.RateLimiting;
using ClaimCheck.Application.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ClaimCheck.API.Claims;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public sealed class ClaimsController(AnalyzeClaimHandler handler) : ControllerBase
{
  private readonly AnalyzeClaimHandler _handler = handler;

  [HttpPost]
  [EnableRateLimiting(RateLimitPolicies.Claims)]
  public async Task<ActionResult<ClaimResponse>> Post(
    [FromBody] ClaimRequest request,
    CancellationToken ct)
  {
    var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    var result = await _handler.HandleAsync(new AnalyzeClaimCommand(request.ClaimText, userId), ct);

    return Ok(new ClaimResponse(
      result.Techniques,
      result.CounterArguments,
      result.TruthfulnessScore,
      result.Explanation));
  }
}
