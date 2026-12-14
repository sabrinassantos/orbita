using Orbita.Gateway.Api;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Api.Health;
using Orbita.Providers.Anthropic;
using Orbita.Providers.Simulated;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrbitaTelemetry();
builder.Services.AddOrbitaGateway();
// Adaptadores disponíveis no MVA. O Anthropic só é registrado com chave (ANTHROPIC_API_KEY ou user-secrets).
builder.Services.AddSimulatedProvider("simulated");
builder.Services.AddAnthropicProvider(
    builder.Configuration["ANTHROPIC_API_KEY"] ?? builder.Configuration["Anthropic:ApiKey"],
    builder.Configuration["Anthropic:BaseUrl"]);

var app = builder.Build();

app.UseMiddleware<RequestIdMiddleware>();
app.UseOfficePage();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapAnthropicEndpoints();
if (app.Environment.IsDevelopment()) app.MapDevToken();

await app.RunAsync();

#pragma warning disable ASP0027 // o WebApplicationFactory exige a classe Program pública e parcial
/// <summary>Visível aos testes de integração (WebApplicationFactory).</summary>
public partial class Program;
#pragma warning restore ASP0027
