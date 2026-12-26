using ClaimCheck.API.Errors;
using ClaimCheck.API.RateLimiting;
using ClaimCheck.Application.Claims;
using ClaimCheck.Infrastructure;
using ClaimCheck.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
  options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var allowedOrigins = builder.Configuration
  .GetSection("Cors:AllowedOrigins")
  .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
  options.AddPolicy("BlazorClient", policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyMethod()
    .AllowAnyHeader()));

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddApiRateLimiting(builder.Configuration);
builder.Services.AddOpenApi();
builder.Services.AddScoped<AnalyzeClaimHandler>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHealthChecks()
  .AddDbContextCheck<AppDbContext>();

var app = builder.Build();

// Runs migrations on startup. If scaling to multiple API instances, replace this
// with a CI/CD migration step to avoid race conditions on simultaneous deploys.
using (var scope = app.Services.CreateScope())
{
  await scope.ServiceProvider
    .GetRequiredService<AppDbContext>()
    .Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
  app.MapOpenApi();
  app.MapScalarApiReference();
}

app.UseExceptionHandler();
app.UseForwardedHeaders();
app.UseCors("BlazorClient");
app.UseAuthentication();
app.UseAuthorization();
// After authentication, so the claims limit can tell users apart
app.UseRateLimiter();
app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
