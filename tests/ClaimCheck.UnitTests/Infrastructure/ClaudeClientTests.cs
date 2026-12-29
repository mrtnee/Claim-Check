using System.Net;
using System.Text;
using System.Text.Json;
using ClaimCheck.Application.Claims;
using ClaimCheck.Domain.Claims;
using ClaimCheck.Infrastructure.Claude;
using Microsoft.Extensions.Options;

namespace ClaimCheck.UnitTests.Infrastructure;

public class ClaudeClientTests
{
  private const string AnalysisJson =
    """{"techniques":["appeal to fear"],"counterArguments":["No evidence."],"truthfulnessScore":3,"explanation":"Mostly false."}""";

  private static readonly ClaudeOptions Options = new()
  {
    ApiKey = "test-key",
    Model = "test-model",
    MaxTokens = 512
  };

  [Fact]
  public async Task AnalyzeAsync_ParsesAnalysisFromTextBlock()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock(AnalysisJson)));

    var result = await client.AnalyzeAsync(ClaimText.Create("Claim"));

    Assert.Equal(["appeal to fear"], result.Techniques);
    Assert.Equal(["No evidence."], result.CounterArguments);
    Assert.Equal(3, result.TruthfulnessScore);
    Assert.Equal("Mostly false.", result.Explanation);
  }

  [Fact]
  public async Task AnalyzeAsync_SkipsNonTextBlocks()
  {
    var body = Envelope("""{"type":"thinking","text":"not json"}""", TextBlock(AnalysisJson));
    var (client, _) = CreateClient(HttpStatusCode.OK, body);

    var result = await client.AnalyzeAsync(ClaimText.Create("Claim"));

    Assert.Equal(3, result.TruthfulnessScore);
  }

  [Fact]
  public async Task AnalyzeAsync_SendsExpectedRequest()
  {
    var (client, handler) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock(AnalysisJson)));

    await client.AnalyzeAsync(ClaimText.Create("The earth is flat"));

    var request = handler.LastRequest!;
    Assert.Equal(HttpMethod.Post, request.Method);
    Assert.Equal("https://api.test/v1/messages", request.RequestUri!.ToString());
    Assert.Equal("test-key", request.Headers.GetValues("x-api-key").Single());
    Assert.Equal("2023-06-01", request.Headers.GetValues("anthropic-version").Single());

    using var json = JsonDocument.Parse(handler.LastRequestBody!);
    var root = json.RootElement;
    Assert.Equal("test-model", root.GetProperty("model").GetString());
    Assert.Equal(512, root.GetProperty("max_tokens").GetInt32());
    Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("system").GetString()));
    var message = root.GetProperty("messages").EnumerateArray().Single();
    Assert.Equal("user", message.GetProperty("role").GetString());
    Assert.Equal("The earth is flat", message.GetProperty("content").GetString());
  }

  [Theory]
  [InlineData(HttpStatusCode.TooManyRequests)]
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.ServiceUnavailable)]
  [InlineData((HttpStatusCode)529)] // Anthropic's "overloaded"
  public async Task AnalyzeAsync_WhenApiIsBusyOrDown_ThrowsUnavailable(HttpStatusCode status)
  {
    var (client, _) = CreateClient(status, """{"type":"error"}""");

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Unavailable, ex.Failure);
    Assert.Contains($"{(int)status}", ex.Message);
  }

  [Theory]
  [InlineData(HttpStatusCode.BadRequest)]
  [InlineData(HttpStatusCode.Unauthorized)]
  public async Task AnalyzeAsync_WhenApiRejectsRequest_ThrowsFailed(HttpStatusCode status)
  {
    var (client, _) = CreateClient(status, """{"type":"error"}""");

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenApiIsUnreachable_ThrowsUnavailable()
  {
    var client = CreateClient(new HttpRequestException("Connection refused"));

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Unavailable, ex.Failure);
    Assert.IsType<HttpRequestException>(ex.InnerException);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenApiTimesOut_ThrowsUnavailable()
  {
    var client = CreateClient(new TaskCanceledException("Timed out", new TimeoutException()));

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Unavailable, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenCallerCancels_DoesNotWrapCancellation()
  {
    var client = CreateClient(new TaskCanceledException("Canceled"));

    await Assert.ThrowsAsync<TaskCanceledException>(() => client.AnalyzeAsync(ClaimText.Create("Claim")));
  }

  [Fact]
  public async Task AnalyzeAsync_WhenTextIsNotJson_ThrowsFailed()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock("Sorry, I can't help with that.")));

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
    Assert.IsType<JsonException>(ex.InnerException, exactMatch: false);
  }

  [Theory]
  [InlineData("""{"techniques":[],"counterArguments":["x"],"truthfulnessScore":0,"explanation":"x"}""")]
  [InlineData("""{"techniques":[],"counterArguments":["x"],"truthfulnessScore":11,"explanation":"x"}""")]
  [InlineData("""{"techniques":[],"counterArguments":["x"],"truthfulnessScore":5}""")]
  [InlineData("null")]
  public async Task AnalyzeAsync_WhenAnalysisIsIncomplete_ThrowsFailed(string analysis)
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock(analysis)));

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenBodyIsNotJson_ThrowsFailed()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, "<html>Bad gateway</html>");

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenNoTextBlock_ThrowsFailed()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope());

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_SkipsThinkingBlocks()
  {
    var thinking = JsonSerializer.Serialize(new { type = "thinking", thinking = "Let me check..." });
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope(thinking, TextBlock(AnalysisJson)));

    var result = await client.AnalyzeAsync(ClaimText.Create("Claim"));

    Assert.Equal(3, result.TruthfulnessScore);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenReplyIsCutOff_ThrowsWithTokenLimit()
  {
    var body = $$"""{"content":[{{TextBlock("{\"techniques\":[")}}],"stop_reason":"max_tokens"}""";
    var (client, _) = CreateClient(HttpStatusCode.OK, body);

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
    Assert.Contains("512-token limit", ex.Message);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenClaudeRefuses_ThrowsRefused()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, """{"content":[],"stop_reason":"refusal"}""");

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Refused, ex.Failure);
  }

  [Fact]
  public async Task AnalyzeAsync_SendsAnalysisSchema()
  {
    var (client, handler) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock(AnalysisJson)));

    await client.AnalyzeAsync(ClaimText.Create("The earth is flat"));

    using var json = JsonDocument.Parse(handler.LastRequestBody!);
    var root = json.RootElement;

    var format = root.GetProperty("output_config").GetProperty("format");
    Assert.Equal("json_schema", format.GetProperty("type").GetString());

    var schema = format.GetProperty("schema");
    string[] fields = ["techniques", "counterArguments", "truthfulnessScore", "explanation"];
    Assert.Equal(fields, schema.GetProperty("properties").EnumerateObject().Select(p => p.Name));
    Assert.Equal(fields, schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
    Assert.False(schema.GetProperty("additionalProperties").GetBoolean());

    var scores = schema.GetProperty("properties").GetProperty("truthfulnessScore").GetProperty("enum");
    Assert.Equal(Enumerable.Range(1, 10), scores.EnumerateArray().Select(s => s.GetInt32()));
  }

  [Fact]
  public async Task AnalyzeAsync_WhenSchemaEnforcementFails_Throws()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, """{"content":[],"stop_reason":"schema_enforcement_failed"}""");

    var ex = await AnalyzeExpectingFailure(client);

    Assert.Equal(ClaimAnalysisFailure.Failed, ex.Failure);
    Assert.Contains("schema", ex.Message);
  }

  private static Task<ClaimAnalysisException> AnalyzeExpectingFailure(ClaudeClient client) =>
    Assert.ThrowsAsync<ClaimAnalysisException>(() => client.AnalyzeAsync(ClaimText.Create("Claim")));

  private static ClaudeClient CreateClient(Exception error)
  {
    var http = new HttpClient(new ThrowingHandler(error)) { BaseAddress = new Uri("https://api.test/") };
    return new ClaudeClient(http, Microsoft.Extensions.Options.Options.Create(Options));
  }

  private static (ClaudeClient Client, StubHandler Handler) CreateClient(HttpStatusCode status, string body)
  {
    var handler = new StubHandler(status, body);
    var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
    return (new ClaudeClient(http, Microsoft.Extensions.Options.Options.Create(Options)), handler);
  }

  private static string TextBlock(string text) =>
    JsonSerializer.Serialize(new { type = "text", text });

  private static string Envelope(params string[] blocks) =>
    $$"""{"content":[{{string.Join(",", blocks)}}]}""";

  private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
  {
    public HttpRequestMessage? LastRequest { get; private set; }
    public string? LastRequestBody { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(
      HttpRequestMessage request,
      CancellationToken cancellationToken)
    {
      LastRequest = request;
      LastRequestBody = request.Content is null
        ? null
        : await request.Content.ReadAsStringAsync(cancellationToken);

      return new HttpResponseMessage(status)
      {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
      };
    }
  }

  private sealed class ThrowingHandler(Exception error) : HttpMessageHandler
  {
    protected override Task<HttpResponseMessage> SendAsync(
      HttpRequestMessage request,
      CancellationToken cancellationToken) => Task.FromException<HttpResponseMessage>(error);
  }
}
