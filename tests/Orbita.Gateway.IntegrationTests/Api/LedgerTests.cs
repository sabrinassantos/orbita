using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Liquidação e liberação direto no ledger: idempotência garantida pelo SQL (só atua em Reserva em aberto).</summary>
public class LedgerTests
{
    private static async Task<(TempTenant T, GatewayFactory F, IBudgetLedger Ledger, ReservationRef Ref, FakeTimeProvider Time)> Arrange(
        bool expired = false)
    {
        var t = await TempTenant.CreateAsync(100, 100);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: time);
        _ = f.CreateClient();
        var created = expired ? BudgetConfig.Now.AddMinutes(-10) : BudgetConfig.Now;
        var expires = expired ? BudgetConfig.Now.AddMinutes(-5) : BudgetConfig.Now.AddMinutes(5);
        var id = await t.SeedOpenAsync(t.Sub(), 10, created, expires);
        return (t, f, f.Services.GetRequiredService<IBudgetLedger>(), new ReservationRef(t.Id, id), time);
    }

    private static Task<string> State(TempTenant t, Guid id) =>
        t.ScalarAsync<string>($"SELECT state FROM budget_reservations WHERE tenant_id = '{t.Id}' AND id = '{id}'");

    private static Task<decimal> SpentTotal(TempTenant t) =>
        t.ScalarAsync<decimal>($"SELECT COALESCE(SUM(settled_usd), 0) FROM budget_reservations WHERE tenant_id = '{t.Id}'");

    [Fact]
    public async Task Settling_twice_counts_the_spend_once_and_keeps_the_first_value()
    {
        var (t, f, ledger, reservation, _) = await Arrange();
        await using var _t = t; using var _f = f;

        await ledger.SettleAsync(reservation, 4m, AuditSamples.For(t.Id), default);
        await ledger.SettleAsync(reservation, 9m, AuditSamples.For(t.Id), default);

        Assert.Equal(4m, await SpentTotal(t));
        Assert.Equal("settled", await State(t, reservation.Id));
    }

    [Fact]
    public async Task Settling_after_a_release_does_nothing()
    {
        var (t, f, ledger, reservation, _) = await Arrange();
        await using var _t = t; using var _f = f;

        await ledger.ReleaseAsync(reservation, AuditSamples.For(t.Id), default);
        await ledger.SettleAsync(reservation, 4m, AuditSamples.For(t.Id), default);

        Assert.Equal("released", await State(t, reservation.Id));
        Assert.Equal(0m, await SpentTotal(t));
    }

    [Fact]
    public async Task Releasing_after_a_settlement_keeps_the_spend()
    {
        var (t, f, ledger, reservation, _) = await Arrange();
        await using var _t = t; using var _f = f;

        await ledger.SettleAsync(reservation, 4m, AuditSamples.For(t.Id), default);
        await ledger.ReleaseAsync(reservation, AuditSamples.For(t.Id), default);

        Assert.Equal("settled", await State(t, reservation.Id));
        Assert.Equal(4m, await SpentTotal(t));
    }

    [Fact]
    public async Task Releasing_twice_is_harmless()
    {
        var (t, f, ledger, reservation, _) = await Arrange();
        await using var _t = t; using var _f = f;

        await ledger.ReleaseAsync(reservation, AuditSamples.For(t.Id), default);
        await ledger.ReleaseAsync(reservation, AuditSamples.For(t.Id), default);

        Assert.Equal("released", await State(t, reservation.Id));
    }

    [Fact]
    public async Task Settling_an_expired_reservation_still_counts_the_real_spend()
    {
        // A resposta já foi paga: o gasto real entra, mesmo que o saldo tenha sido liberado antes (limite declarado na spec).
        var (t, f, ledger, reservation, time) = await Arrange(expired: true);
        await using var _t = t; using var _f = f;

        await ledger.SettleAsync(reservation, 4m, AuditSamples.For(t.Id), default);

        Assert.Equal("settled", await State(t, reservation.Id));
        var usage = await ledger.GetUsageAsync(t.Id, t.Sub(), t.Team, 100m, 100m, default);
        Assert.Equal(4m, usage.Quota.Spent);
        Assert.Equal(0m, usage.Quota.Reserved);
        _ = time;
    }

    [Fact]
    public async Task A_reservation_in_another_tenant_cannot_be_settled_through_this_tenant()
    {
        var (t, f, ledger, reservation, _) = await Arrange();
        await using var _t = t; using var _f = f;
        await using var other = await TempTenant.CreateAsync(100, 100);

        await ledger.SettleAsync(new ReservationRef(other.Id, reservation.Id), 4m, AuditSamples.For(other.Id), default);

        Assert.Equal("open", await State(t, reservation.Id));
    }
}
