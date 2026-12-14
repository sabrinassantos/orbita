using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Orbita.Gateway.Data.Persistence;

/// <summary>
/// Único caminho para obter um <see cref="OrbitaDbContext"/> (ADR-002): abre a conexão, inicia a transação
/// e define <c>app.tenant_id</c> com escopo de transação antes de qualquer consulta. Fora de uma transação
/// com tenant definido o RLS devolve zero linhas.
/// </summary>
public sealed class TenantScopedDbContextFactory(NpgsqlDataSource dataSource, IEnumerable<IInterceptor> interceptors)
{
    public async Task<TenantScope> BeginAsync(string tenantId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
            throw new ArgumentException("O tenant é obrigatório.", nameof(tenantId));

        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        try
        {
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var cmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", connection, transaction))
            {
                cmd.Parameters.AddWithValue("t", tenantId);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            var options = new DbContextOptionsBuilder<OrbitaDbContext>().UseNpgsql(connection).AddInterceptors(interceptors).Options;
            var db = new OrbitaDbContext(options);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
            return new TenantScope(db, connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}

/// <summary>Transação do pedido com o tenant definido. Descartar sem <see cref="CommitAsync"/> desfaz.</summary>
public sealed class TenantScope(OrbitaDbContext db, NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
{
    public OrbitaDbContext Db { get; } = db;

    public Task CommitAsync(CancellationToken cancellationToken = default) => transaction.CommitAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }
}
