using ElternAnker.Api.Features.Chunks;
using ElternAnker.Api.Features.Health;
using ElternAnker.Api.Features.Ping;
using ElternAnker.Api.Features.Sessions;
using ElternAnker.Api.Infrastructure.Extensions;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Aspire Service Defaults: OpenTelemetry, Discovery & default Health Checks (/health, /alive)
builder.AddServiceDefaults();

// OpenAPI & standardized RFC 9457 ProblemDetails error responses
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

builder.Services.AddElternAnkerServices();

var app = builder.Build();

// Aspire default endpoints (/health, /alive)
app.MapDefaultEndpoints();

// Serve the chat UI from wwwroot/
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapStaticAssets();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// Feature Endpoints
app.MapPingEndpoints();
app.MapHealthEndpoints();
app.MapSessionsEndpoints();
app.MapChunksEndpoints();

await app.RunAsync();

// Required for WebApplicationFactory in integration tests
public partial class Program { }
