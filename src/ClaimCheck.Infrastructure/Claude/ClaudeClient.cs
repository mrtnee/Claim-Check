using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClaimCheck.Application.Claims;
using ClaimCheck.Domain.Claims;
using Microsoft.Extensions.Options;

namespace ClaimCheck.Infrastructure.Claude;

public sealed class ClaudeClient(HttpClient http, IOptions<ClaudeOptions> options) : IClaudeClient
{
  private readonly HttpClient _http = http;
  private readonly ClaudeOptions _options = options.Value;

  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    PropertyNameCaseInsensitive = true
  };

  private const string SystemPrompt =
      "You are a propaganda analysis expert. When given a claim, analyze it for propaganda " +
      "techniques, logical fallacies, and factual accuracy.\n\n" +
      "Required fields:\n" +
      "- \"techniques\": string[] — propaganda techniques / logical fallacies found (empty array if none)\n" +
      "- \"counterArguments\": string[] — concise counter-arguments or corrective evidence (at least one, at most five)\n" +
      "- \"truthfulnessScore\": int 1–10 (1 = completely false, 10 = completely true)\n" +
      "- \"explanation\": string — neutral 2-4 sentence analysis\n\n" +
      "Example: {\"techniques\":[\"appeal to fear\"],\"counterArguments\":[\"Studies show...\"],\"truthfulnessScore\":3,\"explanation\":\"...\"}";

  private static readonly object AnalysisSchema = new
  {
    type = "object",
    properties = new
    {
      techniques = new { type = "array", items = new { type = "string" } },
      counterArguments = new { type = "array", items = new { type = "string" }, minItems = 1 },
      truthfulnessScore = new { type = "integer", @enum = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 } },
      explanation = new { type = "string" }
    },
    required = new[] { "techniques", "counterArguments", "truthfulnessScore", "explanation" },
    additionalProperties = false
  };

  public async Task<ClaimAnalysisResult> AnalyzeAsync(ClaimText claim, CancellationToken ct = default)
  {
    var requestBody = new
    {
      model = _options.Model,
      max_tokens = _options.MaxTokens,
      system = SystemPrompt,
      messages = new[]
      {
        new { role = "user", content = claim.Value }
      },
      output_config = new
      {
        format = new
        {
          type = "json_schema",
          schema = AnalysisSchema
        }
      }
    };

    using var request = new HttpRequestMessage(HttpMethod.Post, "v1/messages");
    request.Headers.Add("x-api-key", _options.ApiKey);
    request.Headers.Add("anthropic-version", "2023-06-01");
    request.Content = JsonContent.Create(requestBody);

    using var response = await SendAsync(request, ct);

    if (!response.IsSuccessStatusCode)
    {
      var error = await response.Content.ReadAsStringAsync(ct);
      throw new ClaimAnalysisException(
        IsTransient(response.StatusCode) ? ClaimAnalysisFailure.Unavailable : ClaimAnalysisFailure.Failed,
        $"Anthropic API returned {(int)response.StatusCode}: {Shorten(error)}");
    }

    AnthropicResponse? envelope;
    try
    {
      envelope = await response.Content.ReadFromJsonAsync<AnthropicResponse>(JsonOptions, ct);
    }
    catch (JsonException ex)
    {
      throw Failed("Anthropic API returned a body that is not valid JSON.", ex);
    }

    // Check before reading the content: these can all come back with partial text or none at all.
    if (envelope?.StopReason == "max_tokens")
      throw Failed($"Claude's reply was cut off at the {_options.MaxTokens}-token limit. Increase Anthropic:MaxTokens.");

    if (envelope?.StopReason == "refusal")
      throw new ClaimAnalysisException(ClaimAnalysisFailure.Refused, "Claude declined to analyze this claim.");

    if (envelope?.StopReason == "schema_enforcement_failed")
      throw Failed("Claude's reply did not conform to the requested schema.");

    var text = envelope?.Content?.FirstOrDefault(c => c.Type == "text")?.Text
      ?? throw Failed("Claude's reply has no text.");

    ClaimAnalysisResult? result;
    try
    {
      result = JsonSerializer.Deserialize<ClaimAnalysisResult>(text, JsonOptions);
    }
    catch (JsonException ex)
    {
      throw Failed($"Claude's reply is not valid analysis JSON: {Shorten(text)}", ex);
    }

    if (result is null
        || result.TruthfulnessScore is < 1 or > 10
        || string.IsNullOrWhiteSpace(result.Explanation))
      throw Failed($"Claude's reply is missing required fields: {Shorten(text)}");

    return result;
  }

  private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
  {
    try
    {
      return await _http.SendAsync(request, ct);
    }
    catch (HttpRequestException ex)
    {
      throw new ClaimAnalysisException(ClaimAnalysisFailure.Unavailable, "Could not reach the Anthropic API.", ex);
    }
    catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
    {
      throw new ClaimAnalysisException(
        ClaimAnalysisFailure.Unavailable,
        $"The Anthropic API did not respond within {_http.Timeout.TotalSeconds:0} seconds.",
        ex);
    }
  }

  private static bool IsTransient(HttpStatusCode status) =>
    status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

  private static ClaimAnalysisException Failed(string message, Exception? inner = null) =>
    new(ClaimAnalysisFailure.Failed, message, inner);

  private static string Shorten(string text) =>
    text.Length <= 300 ? text : text[..300] + "...";

  private sealed record AnthropicResponse(
    [property: JsonPropertyName("content")] AnthropicContentBlock[]? Content,
    [property: JsonPropertyName("stop_reason")] string? StopReason
  );

  private sealed record AnthropicContentBlock(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("text")] string? Text
  );
}
