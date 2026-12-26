using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace ClaimCheck.Web.Services;

public interface IAuthService
{
  Task<string[]> RegisterAsync(string email, string password);
  // Returns null on success, otherwise a message to show
  Task<string?> LoginAsync(string email, string password);
  Task LogoutAsync();
  Task<string?> GetTokenAsync();
}

public sealed class AuthService : IAuthService
{
  private const string TokenKey = "authToken";

  private readonly HttpClient _http;
  private readonly IJSRuntime _js;
  private readonly IServiceProvider _sp;

  public AuthService(HttpClient http, IJSRuntime js, IServiceProvider sp)
  {
    _http = http;
    _js = js;
    _sp = sp;
  }

  public async Task<string[]> RegisterAsync(string email, string password)
  {
    var response = await _http.PostAsJsonAsync("api/auth/register", new { email, password });

    if (response.IsSuccessStatusCode)
      return [];

    // Identity's validation errors come back as a plain list; anything else is problem details
    if (response.StatusCode != HttpStatusCode.BadRequest)
      return [await ApiErrors.ReadMessageAsync(response)];

    try
    {
      var errors = await response.Content.ReadFromJsonAsync<string[]>();
      return errors ?? ["Registration failed."];
    }
    catch
    {
      return [$"Registration failed (HTTP {(int)response.StatusCode})."];
    }
  }

  public async Task<string?> LoginAsync(string email, string password)
  {
    var response = await _http.PostAsJsonAsync("api/auth/login", new { email, password });

    if (response.StatusCode == HttpStatusCode.Unauthorized)
      return "Invalid email or password.";

    if (!response.IsSuccessStatusCode)
      return await ApiErrors.ReadMessageAsync(response);

    var result = await response.Content.ReadFromJsonAsync<LoginResponse>();
    if (result?.Token is null)
      return "Login failed. Please try again.";

    await _js.InvokeVoidAsync("localStorage.setItem", TokenKey, result.Token);
    NotifyChanged();
    return null;
  }

  public async Task LogoutAsync()
  {
    await _js.InvokeVoidAsync("localStorage.removeItem", TokenKey);
    NotifyChanged();
  }

  public async Task<string?> GetTokenAsync() =>
    await _js.InvokeAsync<string?>("localStorage.getItem", TokenKey);

  private void NotifyChanged()
  {
    var provider = (JwtAuthStateProvider)_sp.GetRequiredService<AuthenticationStateProvider>();
    provider.NotifyChanged();
  }

  private sealed record LoginResponse(string Token);
}
