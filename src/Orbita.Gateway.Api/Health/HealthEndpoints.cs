using Npgsql;

namespace Orbita.Gateway.Api.Health;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Vivo: não toca o banco.
        app.MapGet("/health/live", () => Results.Json(new { status = "ok" }));

        // Pronto: depende do Postgres com o papel da aplicação. Sem tenant, sem dado, sem detalhes de conexão.
        app.MapGet("/health/ready", async (NpgsqlDataSource db, ILoggerFactory loggers, CancellationToken ct) =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                await using var conn = await db.OpenConnectionAsync(timeout.Token);
                await using var cmd = new NpgsqlCommand("SELECT 1", conn);
                await cmd.ExecuteScalarAsync(timeout.Token);
                return Results.Json(new { status = "ok" });
            }
            catch (Exception ex)
            {
                loggers.CreateLogger("Orbita.Gateway.Health").LogWarning("ready indisponível: {ErrorType} sqlstate={SqlState}", ex.GetType().Name, (ex as PostgresException)?.SqlState ?? "n/a");
                return Results.Json(new { status = "unavailable" }, statusCode: 503);
            }
        });
    }
}
