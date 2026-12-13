# Design

## Context

O pipeline (`MessagePipeline`) e o Core sem provedor nem EF Core já existem (changes 1 e 2). As changes 3b e 4 precisam de duas chaves: bloqueio de orçamento contra só aviso e mascaramento de segredos. `docs/decisoes-mva.md` fixa o mínimo: costura `IFeatureFlags` e duas flags simples em configuração (Microsoft.FeatureManagement), sem filtro por Tenant e Plano. O `Orbita.Gateway.Core` só referencia `Microsoft.Extensions.AI.Abstractions` e `DependencyInjection.Abstractions`, e o teste de arquitetura proíbe provedores, EF Core e Npgsql.

Restrições: Gateway sem estado; 12-factor (configuração por variável de ambiente); conteúdo nunca em log.

## Goals / Non-Goals

**Goals:** costura estável para o núcleo; padrão seguro (ligado); falha cedo se a configuração estiver incompleta; troca futura da implementação (filtro por Tenant e Plano) sem tocar nas regras.

**Non-Goals:** consumir as flags (changes 3b e 4), avaliação por Tenant, Plano ou percentual, alteração em tempo de execução, painel.

## Decisions

### 1. Interface no Core, pacote na Api
```csharp
namespace Orbita.Gateway.Core.Features;
public interface IFeatureFlags { ValueTask<bool> IsEnabledAsync(Feature feature, CancellationToken ct = default); }
public enum Feature { BudgetBlocking, SecretMasking }   // o nome do membro é o nome da flag na configuração
```
Enum, e não `string`, para o compilador recusar nome errado nos chamadores (evita Primitive Obsession); só o adaptador converte para o nome que o `IFeatureManager` usa. `ValueTask` e `CancellationToken` porque filtros futuros (por Tenant) farão I/O. Alternativa recusada: injetar `IFeatureManager` direto no Core; quebraria o teste de arquitetura e a troca de implementação.

### 2. Adaptador `ConfigurationFeatureFlags` na Api
Implementa `IFeatureFlags` delegando em `IFeatureManager.IsEnabledAsync`. Valor fora do enum (cast inválido) lança `ArgumentOutOfRangeException` (erro de programação), porque o `FeatureManagement` trata flag ausente como falso e isso desligaria o bloqueio sem aviso. Registro: `services.AddFeatureManagement()` lendo a seção padrão `FeatureManagement`; `IFeatureFlags` singleton (o `IFeatureManager` lê a configuração a cada consulta, então não há cache próprio).

### 3. Padrão ligado e validação na inicialização
`appsettings.json` declara `"FeatureManagement": { "BudgetBlocking": true, "SecretMasking": true }`. Como flag ausente vira falso (a escolha pior para as duas), a checagem fica em `FeatureFlagsValidator` (classe pura, testável sem subir o Gateway), executada por um `FeatureFlagsStartupCheck` próprio (o `StartupValidation` existente continua só com autenticação, Catálogo e Rota, para cada área mudar por um motivo só): para cada membro de `Feature`, `IConfiguration["FeatureManagement:<nome>"]` precisa existir e passar em `bool.TryParse`; senão a inicialização falha listando os nomes. Só a forma booleana simples é aceita (o formato com `EnabledFor` e filtros fica para a Fase 2) e, se aparecer, a mensagem diz que o formato não é suportado, em vez de "ausente". `bool.TryParse` aceita `true` e `false` sem diferenciar maiúsculas. Alternativa recusada: padrão no código quando ausente; esconde a decisão e o teste "variável vazia" passaria sem ninguém ter escolhido.

### 4. Semântica das flags (para as changes consumidoras)
- `BudgetBlocking` ligada: orçamento estourado vira `429 budget_exceeded`. Desligada: o pedido segue, a Reserva ainda é registrada e a resposta traz o aviso `x-orbita-budget-warning`; o desenho exato fica na change 3b.
- `SecretMasking` desligada afeta só os padrões de segredo; CPF e e-mail seguem sempre mascarados (o doc não torna a PII opcional).
Registrar essas semânticas na spec de `gateway-budget` e `gateway-audit-pii` ao propô-las.

### 5. Log
Na inicialização, um log informativo lista `nome=valor` das flags. Nenhum valor de pedido, Tenant ou Usuário entra.

### 6. Testes
Unitários do adaptador e do validador, inclusive a recarga da configuração (projeto `Orbita.Gateway.UnitTests`, que passa a referenciar a Api; sem banco) com `ConfigurationBuilder` em memória (ligada, desligada, nome desconhecido). Integração: `WebApplicationFactory` com a configuração sobrescrita e com a variável de ambiente real `FeatureManagement__X` (coleção sem paralelismo, porque a variável é estado do processo) (flag removida e valor `talvez` falham ao subir; flag extra é ignorada; padrão do repositório liga as duas). Arquitetura: acrescenta `Microsoft.FeatureManagement` à lista `Forbidden` do `CoreDependencyTests`.

### 7. Auditoria de pacotes (acrescentada no apply)
`Microsoft.Bcl.Cryptography` 10.0.2 (transitivo do JwtBearer) tinha vulnerabilidade de gravidade alta (aviso `NU1903`, já existente). Corrigido com referência direta à 10.0.16 na `Api`, sem suprimir o aviso. Um `Directory.Build.props` na raiz liga `NuGetAudit` com `NuGetAuditMode=all` e transforma `NU1901` a `NU1904` em erro de build, para o problema não voltar em silêncio.

## Risks / Trade-offs

- **Mudar flag exige reiniciar o container:** aceito no MVA (sem painel). Com configuração por arquivo, o `FeatureManagement` enxerga alterações recarregadas, mas o compose usa variável de ambiente.
- **Flag sem filtro vale para todos os Tenants:** declarado como simples de propósito; a apresentação mostra o reforço da Fase 2.
- **Rigidez da validação:** um valor booleano em formato alternativo (por exemplo, `1`) falha ao subir. Mais barato que interpretar errado.

## Migration Plan

Sem banco. Ao aplicar: atualizar `docs/decisoes-mva.md` (nomes, padrão ligado, falha na inicialização) e `GLOSSARY.md` se houver termo novo (**Feature flag**); depois o código. Rollback: remover o registro e o pacote; nenhuma outra change depende dele ainda.

## Open Questions

- Nenhuma bloqueante. Confirmar na change 3b se o modo "só aviso" ainda registra a Reserva (assumido que sim).
