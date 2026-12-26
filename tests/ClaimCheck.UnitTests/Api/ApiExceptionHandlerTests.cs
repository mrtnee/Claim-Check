using System.Text.Json;
using ClaimCheck.API.Errors;
using ClaimCheck.Application.Claims;
using ClaimCheck.Domain.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClaimCheck.UnitTests.Api;

public class ApiExceptionHandlerTests
{
  public static TheoryData<Exception, int, string> HandledExceptions => new()
  {
    { new ClaimValidationException("Claim text is required."), 400, "Claim text is required." },
    { Analysis(ClaimAnalysisFailure.Unavailable), 503, "busy right now" },
    { Analysis(ClaimAnalysisFailure.Refused), 422, "Try rephrasing it" },
    { Analysis(ClaimAnalysisFailure.Failed), 502, "didn't complete" }
  };

  [Theory]
  [MemberData(nameof(HandledExceptions))]
  public async Task TryHandleAsync_WritesFriendlyProblem(Exception exception, int status, string detail)
  {
    var context = CreateContext();

    var handled = await CreateHandler(context).TryHandleAsync(context, exception, CancellationToken.None);

    Assert.True(handled);
    Assert.Equal(status, context.Response.StatusCode);
    using var body = await ReadBody(context);
    Assert.Equal(status, body.RootElement.GetProperty("status").GetInt32());
    Assert.Contains(detail, body.RootElement.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task TryHandleAsync_DoesNotLeakInternalMessage()
  {
    var context = CreateContext();
    var exception = new ClaimAnalysisException(ClaimAnalysisFailure.Failed, "Anthropic API returned 401: invalid x-api-key");

    await CreateHandler(context).TryHandleAsync(context, exception, CancellationToken.None);

    using var body = await ReadBody(context);
    Assert.DoesNotContain("x-api-key", body.RootElement.GetRawText());
  }

  [Fact]
  public async Task TryHandleAsync_LeavesUnexpectedExceptionsToDefaultHandler()
  {
    var context = CreateContext();

    var handled = await CreateHandler(context)
      .TryHandleAsync(context, new NullReferenceException(), CancellationToken.None);

    Assert.False(handled);
    Assert.Equal(0, context.Response.Body.Length);
  }

  private static ClaimAnalysisException Analysis(ClaimAnalysisFailure failure) =>
    new(failure, "Internal detail");

  private static DefaultHttpContext CreateContext() => new()
  {
    RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider(),
    Response = { Body = new MemoryStream() }
  };

  private static ApiExceptionHandler CreateHandler(HttpContext context) =>
    new(context.RequestServices.GetRequiredService<IProblemDetailsService>(), NullLogger<ApiExceptionHandler>.Instance);

  private static async Task<JsonDocument> ReadBody(HttpContext context)
  {
    context.Response.Body.Position = 0;
    return await JsonDocument.ParseAsync(context.Response.Body);
  }
}
