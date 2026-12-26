using System.Net.Http.Json;
using System.Text.Json;

namespace ClaimCheck.Web.Services;

public sealed class ApiException(string message) : Exception(message);

internal static class ApiErrors
{
  public static async Task<string> ReadMessageAsync(HttpResponseMessage response, CancellationToken ct = default)
  {
    try
    {
      var problem = await response.Content.ReadFromJsonAsync<Problem>(ct);
      if (!string.IsNullOrWhiteSpace(problem?.Detail))
        return problem.Detail;
    }
    catch (Exception ex) when (ex is JsonException or NotSupportedException)
    {
      // Not a problem details body
    }

    return $"Something went wrong (HTTP {(int)response.StatusCode}). Please try again.";
  }

  private sealed record Problem(string? Detail);
}
