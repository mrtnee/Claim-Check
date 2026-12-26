using ClaimCheck.Application.Claims;
using ClaimCheck.Domain.Claims;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ClaimCheck.API.Errors;

// Turns the exceptions the app expects into problem details with a message the user can act on.
// Anything else is left to the default handler, which returns a generic 500.
public sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
  public async ValueTask<bool> TryHandleAsync(
      HttpContext context,
      Exception exception,
      CancellationToken ct)
  {
    var problem = exception switch
    {
      ClaimValidationException e => Problem(
        StatusCodes.Status400BadRequest, "Invalid claim", e.Message),

      ClaimAnalysisException { Failure: ClaimAnalysisFailure.Unavailable } => Problem(
        StatusCodes.Status503ServiceUnavailable, "Analysis unavailable",
        "The analysis service is busy right now. Please try again in a minute."),

      ClaimAnalysisException { Failure: ClaimAnalysisFailure.Refused } => Problem(
        StatusCodes.Status422UnprocessableEntity, "Claim not analyzed",
        "This claim couldn't be analyzed. Try rephrasing it."),

      ClaimAnalysisException => Problem(
        StatusCodes.Status502BadGateway, "Analysis failed",
        "The analysis didn't complete. Please try again."),

      _ => null
    };

    if (problem is null)
      return false;

    if (exception is ClaimAnalysisException analysisException)
      logger.LogWarning(exception, "Claim analysis failed ({Failure})", analysisException.Failure);

    context.Response.StatusCode = problem.Status!.Value;
    return await problemDetails.TryWriteAsync(new ProblemDetailsContext
    {
      HttpContext = context,
      Exception = exception,
      ProblemDetails = problem
    });
  }

  private static ProblemDetails Problem(int status, string title, string detail) =>
    new() { Status = status, Title = title, Detail = detail };
}
