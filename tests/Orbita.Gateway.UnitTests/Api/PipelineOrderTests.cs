using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Api;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;

namespace Orbita.Gateway.UnitTests.Api;

/// <summary>
/// A ordem de registro dos passos é a ordem de execução, e cada passo lê o que os anteriores gravaram no <see cref="RequestContext"/>
/// (muitos com <c>!</c>). Reordenar o registro quebraria em tempo de execução, então o teste fixa a ordem. Só lê o registro: não sobe host nem banco.
/// </summary>
public class PipelineOrderTests
{
    private static IReadOnlyList<Type?> RegisteredSteps()
    {
        var services = new ServiceCollection();
        services.AddOrbitaGateway();
        return services.Where(d => d.ServiceType == typeof(IPipelineStep)).Select(d => d.ImplementationType).ToList();
    }

    [Fact]
    public void Steps_run_in_the_order_each_one_needs_what_the_previous_ones_wrote()
    {
        Assert.Equal(
        [
            typeof(ResolveUserStep),       // grava User (Plano e Equipe): a Rota e o orçamento leem
            typeof(StreamingStep),
            typeof(ValidateRequestStep),
            typeof(MaskingStep),           // antes da estimativa: a Rota, o limite de entrada e a Reserva leem o texto mascarado
            typeof(EstimateTokensStep),    // grava EstimatedInputTokens
            typeof(RouteStep),             // grava RequestedAlias, Route e Model
            typeof(InputSizeStep),         // lê Model e EstimatedInputTokens
            typeof(LimitAndReserveStep),   // lê Model, User e EstimatedInputTokens; grava a Reserva
            typeof(ProviderCallStep),      // só depois de reservar; lê Model; grava Response
            typeof(CostStep),              // lê Response e Model; grava Usage e Cost
            typeof(RestoreStep),           // lê Response e a sessão de Mascaramento
        ], RegisteredSteps());
    }

    [Fact]
    public void Every_registered_step_is_a_concrete_type_the_test_can_see()
    {
        // Se alguém registrar um passo por fábrica (lambda), ImplementationType é nulo e a ordem acima deixa de ser verificável.
        Assert.DoesNotContain(RegisteredSteps(), t => t is null);
    }
}
