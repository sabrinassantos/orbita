using Orbita.Gateway.Api;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Api.Health;
using Orbita.Providers.Simulated;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOrbitaGateway();
// Adaptadores disponíveis no MVA. O Anthropic entra na change gateway-budget.
builder.Services.AddSimulatedProvider("simulated");

var app = builder.Build();

app.UseMiddleware<RequestIdMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapAnthropicEndpoints();
if (app.Environment.IsDevelopment()) app.MapDevToken();

app.Run();

/// <summary>Visível aos testes de integração (WebApplicationFactory).</summary>
public partial class Program;
