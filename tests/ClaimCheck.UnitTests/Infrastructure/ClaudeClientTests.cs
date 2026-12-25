using System.Net;
using System.Text;
using System.Text.Json;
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

  [Fact]
  public async Task AnalyzeAsync_WhenApiReturnsError_Throws()
  {
    var (client, _) = CreateClient(HttpStatusCode.TooManyRequests, """{"type":"error"}""");

    await Assert.ThrowsAsync<HttpRequestException>(() => client.AnalyzeAsync(ClaimText.Create("Claim")));
  }

  [Fact]
  public async Task AnalyzeAsync_WhenTextIsNotJson_Throws()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope(TextBlock("Sorry, I can't help with that.")));

    await Assert.ThrowsAsync<JsonException>(() => client.AnalyzeAsync(ClaimText.Create("Claim")));
  }

  [Fact]
  public async Task AnalyzeAsync_WhenNoTextBlock_Throws()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, Envelope());

    await Assert.ThrowsAsync<InvalidOperationException>(() => client.AnalyzeAsync(ClaimText.Create("Claim")));
  }

  [Fact]
  public async Task AnalyzeAsync_WhenReplyIsCutOff_ThrowsWithTokenLimit()
  {
    var body = $$"""{"content":[{{TextBlock("{\"techniques\":[")}}],"stop_reason":"max_tokens"}""";
    var (client, _) = CreateClient(HttpStatusCode.OK, body);

    var ex = await Assert.ThrowsAsync<InvalidOperationException>(
      () => client.AnalyzeAsync(ClaimText.Create("Claim")));

    Assert.Contains("512-token limit", ex.Message);
  }

  [Fact]
  public async Task AnalyzeAsync_WhenClaudeRefuses_ThrowsClearError()
  {
    var (client, _) = CreateClient(HttpStatusCode.OK, """{"content":[],"stop_reason":"refusal"}""");

    var ex = await Assert.ThrowsAsync<InvalidOperationException>(
      () => client.AnalyzeAsync(ClaimText.Create("Claim")));

    Assert.Contains("declined", ex.Message);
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
}
