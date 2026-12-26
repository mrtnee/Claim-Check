using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ClaimCheck.API.RateLimiting;

public static class RateLimitPolicies
{
  public const string Claims = "claims";
  public const string Auth = "auth";
}

public sealed class RateLimitingOptions
{
  public const string SectionName = "RateLimiting";

  public int ClaimsPerHour { get; init; } = 10;
  public int AuthRequestsPerMinute { get; init; } = 10;
}

public static class RateLimitingSetup
{
  public static IServiceCollection AddApiRateLimiting(
      this IServiceCollection services,
      IConfiguration configuration)
  {
    var limits = configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
      ?? new RateLimitingOptions();

    services.AddRateLimiter(options =>
    {
      options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
      options.OnRejected = (context, ct) => WriteRejectionAsync(context, limits, ct);

      // Every analysis is a paid Claude call, so each signed-in user gets their own allowance.
      // A sliding window stops the burst a fixed window allows when two windows meet.
      options.AddPolicy(RateLimitPolicies.Claims, context =>
        RateLimitPartition.GetSlidingWindowLimiter(
          context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
          _ => new SlidingWindowRateLimiterOptions
          {
            PermitLimit = limits.ClaimsPerHour,
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0
          }));

      // Login and registration happen before there is a user, so limit them per IP address.
      // This slows down password guessing and creating many accounts to get more analyses.
      options.AddPolicy(RateLimitPolicies.Auth, context =>
        RateLimitPartition.GetFixedWindowLimiter(
          context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
          _ => new FixedWindowRateLimiterOptions
          {
            PermitLimit = limits.AuthRequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
          }));
    });

    return services;
  }

  private static async ValueTask WriteRejectionAsync(
      OnRejectedContext context,
      RateLimitingOptions limits,
      CancellationToken ct)
  {
    var http = context.HttpContext;

    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
      http.Response.Headers.RetryAfter =
        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

    var policy = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
    var detail = policy == RateLimitPolicies.Claims
      ? $"You can analyze up to {limits.ClaimsPerHour} claims per hour. Please try again later."
      : "Too many attempts. Please wait a minute and try again.";

    var problemDetails = http.RequestServices.GetRequiredService<IProblemDetailsService>();
    await problemDetails.WriteAsync(new ProblemDetailsContext
    {
      HttpContext = http,
      ProblemDetails = new ProblemDetails
      {
        Status = StatusCodes.Status429TooManyRequests,
        Title = "Too many requests",
        Detail = detail
      }
    });
  }
}
