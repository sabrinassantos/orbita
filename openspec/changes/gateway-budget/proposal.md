# Proposal

## Why

O desafio exige "orçamento mensal por equipe, com aviso e bloqueio". Hoje o Gateway (changes 1 a 3) autentica, roteia e chama o Provedor, mas **não gasta nem limita nada**: o custo é calculado e descartado, os Tetos e Cotas do seed são só dados, e nada impede um Usuário (ou um agente em loop) de esgotar o orçamento da Equipe ou a vazão dos colegas. Esta change (3b de 8) fecha o orçamento: **Reserva** atômica sob concorrência, **Liquidação**, aviso e bloqueio por **Cota** e **Teto da equipe**, resiliência frente ao Provedor, limites de vazão por Usuário e o medidor `GET /v1/usage` que o Office e o Dev vão exibir. O adaptador Anthropic entra aqui porque o erro do Provedor real (timeout, `429`, 5xx) é o que a resiliência precisa traduzir, e porque os evals e a demonstração dependem dele.

## What Changes

- **Reserva e Liquidação** (`IBudgetLedger`, implementada em `Orbita.Gateway.Data`): antes de chamar o Provedor, o Gateway reserva `tokens de entrada estimados × preço de entrada + max_tokens × preço de saída` (preços do Catálogo, estimador único da change 2). Na mesma transação, trava a linha da Equipe (`SELECT ... FOR UPDATE`, SQL cru), soma as Reservas vigentes e o gasto liquidado do mês, confere **Cota** e **Teto da equipe** e insere a Reserva. Depois da resposta, a **Liquidação** troca a Reserva pelo custo real. Erro do Provedor, cancelamento ou exceção liberam a Reserva.
- **Reserva com validade** (padrão 5 minutos, em configuração): Reserva vencida é ignorada no saldo, sem rotina em segundo plano. A configuração é validada na inicialização contra o tempo máximo da chamada ao Provedor.
- **Aviso e bloqueio:** a 80% do limite mais próximo a resposta segue com `x-orbita-budget-warning`; se a Reserva passar de 100%, `429 budget_exceeded` sem chamar o Provedor. Os dois percentuais ficam em configuração (hipóteses nossas, não do desafio). O bloqueio fica atrás da feature flag `BudgetBlocking`: desligada, o pedido segue só com o aviso, e a Reserva ainda é registrada.
- **Mês em UTC** (reinicia no dia 1 às 00:00 UTC); a Reserva e a sua Liquidação contam no mês em que a Reserva foi criada.
- **Resiliência frente ao Provedor:** timeout por chamada e no máximo 1 retry com backoff (respeita `retry-after`, até um teto), só para erro de conexão, `429` ou 5xx do Provedor. Falha após o retry: `502 provider_error`, `504 provider_timeout` ou `429 provider_rate_limited` com `retry-after`. O retry reaproveita a mesma Reserva.
- **Limites de vazão por Usuário**, calculados no Postgres, sem estado em memória: **rate limit** (Reservas do Usuário nos últimos 60 s, `429 rate_limited` com `retry-after`) e **limite de pedidos simultâneos** (Reservas em aberto e vigentes, `429 concurrency_limit_exceeded`). Ordem das checagens: rate limit, concorrência, orçamento. O pedido barrado não cria Reserva.
- **`GET /v1/usage`:** consumo do Usuário autenticado no mês corrente (Cota e Teto da equipe), fonte do medidor do Office e do Dev.
- **Adaptador `Orbita.Providers.Anthropic`:** `IChatClient` por chave de provedor, chave só por variável de ambiente ou `user-secrets`, erros do Provedor convertidos para o vocabulário canônico. Sem a chave, o Gateway opera só com o Simulated.
- **Banco:** migration `V004` com a tabela de Reservas (com `tenant_id`, RLS forçado e `GRANT` mínimo ao papel da aplicação) e o privilégio de travar a linha da Equipe.
- **Simulated** ganha erros e atrasos programáveis por chamada (para testar retry, timeout e `429` do Provedor) e fica determinístico como antes.
- **Pipeline:** novos passos de limites, Reserva, Liquidação e liberação (compensação) entre a checagem de tamanho de entrada e o Provedor, e depois dele.
- **Log do pedido** passa a trazer metadados do orçamento (valor reservado, custo, motivo do bloqueio). Nunca conteúdo.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Plano, cota e orçamento" (seção inteira, exceto o que depende de streaming): Teto obrigatório, Reserva atômica, validade da Reserva, aviso a 80% e bloqueio a 100%, mês UTC, Reserva que cruza a virada do mês, erro do Provedor libera a Reserva, testes de concorrência e de queda do Gateway.
- "Endpoints e erros": `429 budget_exceeded`, `429 provider_rate_limited`, `502 provider_error`, `504 provider_timeout`, `GET /v1/usage`.
- "Preparação para escalar": costura `IBudgetLedger`, "Limites de vazão (MVA, change `gateway-budget`)", feature flag `BudgetBlocking`.
- "Modelos e catálogo": tokens de cache cobrados pelo preço de entrada com aviso em log; adaptador Anthropic.
- "Corte do prazo": Teto da equipe com aviso e bloqueio, Reserva atômica.

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| Os códigos `429 rate_limited` e `429 concurrency_limit_exceeded` e o header `retry-after` neles | A seção de limites já os cita, mas a lista de erros de "Endpoints e erros" não. |
| Formato de `GET /v1/usage` (campos, `reserved_usd` e `percent`) | O doc só diz "gasto, limite e percentual" para a Cota e "gasto e limite" para o Teto. |
| Formato do `x-orbita-budget-warning` (`<limite>=<percentual>`, ex.: `team_cap=92`) | O doc só nomeia o header. |
| O aviso é calculado na Reserva, contando a própria Reserva | Mais conservador que esperar a Liquidação; a Reserva superestima e a Liquidação devolve a diferença. |
| Com `BudgetBlocking` desligada a Reserva é registrada mesmo acima de 100% | O doc assumia "sim"; fica decidido. Rate limit e concorrência **não** dependem da flag. |
| Liquidação fora da transação da auditoria nesta change | A auditoria é da change 4 (`gateway-audit-pii`), que passa a gravar a linha na mesma transação da Liquidação (ver `design.md`). |
| `GRANT UPDATE` em coluna de `teams` só para a trava `FOR UPDATE` | O Postgres exige privilégio de `UPDATE` para `SELECT ... FOR UPDATE`; ver `design.md`. |

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Streaming (retry só antes do primeiro byte, liquidação de stream cortado, validade da Reserva contra o stream inteiro) | Streaming fora do MVA (`400 streaming_not_supported`). A validação da validade já usa o timeout total da chamada, pronta para o stream da Fase 1. |
| Linha na **Trilha de auditoria**, `503` por falha de gravação, Liquidação e auditoria na mesma transação | Change 4 (`gateway-audit-pii`). Aqui o pedido bloqueado só aparece no log estruturado. |
| Mascaramento antes do estimador | Change 4. O estimador lê o texto como chega, como na change 2. |
| Métricas OpenTelemetry (custo, tokens, retries do cliente) | Change `gateway-observability`. |
| API de administração (criar equipe, alterar Teto) | Change `gateway-admin`, primeiro corte do prazo; o seed já atende. |
| Painel de custo por equipe para gestão, limite diário, cache de respostas, degradação por orçamento | Roadmap (Fases 1 e 2) e ideia futura sem fase. |
| Rate limit agregado por Tenant | Fase 2; até lá o `429 provider_rate_limited` cobre o esgotamento da quota do Provedor de forma reativa. |
| Circuit breaker e failover entre Provedores | Fase 3: só compensam com mais de um Provedor por alias. |
| Idempotência (cobrança dupla em retry do cliente) | Fase 1, limite conhecido declarado no documento de arquitetura. |
| Preços reais no Catálogo | Dependem de a Sabrina confirmar na página oficial de preços. A change não inventa valores; ver `design.md` (Open Questions). |
| Prompt caching e tokens de cache com preço próprio | Fase 2. Aqui, tokens de cache cobram pelo preço de entrada com aviso em log. |
| `tools` encaminhado ao Provedor e `tool_use` na resposta | Mantido o limite da change 2: `tools` só serve de sinal da Rota. |

## Histórias de usuário

1. **Como membro, quero que meus pedidos sejam bloqueados quando eu ou minha Equipe esgotamos o orçamento, e avisados antes disso, para não ser surpreendido nem estourar o limite.**
   - A 80% da Cota ou do Teto da equipe a resposta `200` traz `x-orbita-budget-warning`; Reserva que passaria de 100% devolve `429 budget_exceeded`, sem chamar o Provedor.
   - Dois Usuários da mesma Equipe esgotam o Teto juntos, mesmo com Cota individual sobrando.
   - Com `BudgetBlocking` desligada, o pedido que passaria de 100% segue com o aviso.
2. **Como tenant_admin, quero que o orçamento por Equipe valha sob carga real e nunca estoure, para confiar no Teto que defini.**
   - 20 pedidos paralelos contra um saldo que comporta 5 resultam em exatamente 5 `200` e 15 `429`, tanto no Teto quanto na Cota.
   - Reserva e Liquidação são transacionais; Reserva vencida é ignorada; queda do Gateway no meio do pedido não trava o saldo.
3. **Como operação da Órbita, quero que falha ou lentidão do Provedor não prenda saldo nem vire erro confuso, para o cliente saber o que aconteceu e o orçamento ficar correto.**
   - Timeout, retry único e erros `502`, `504` e `429 provider_rate_limited` distintos de `budget_exceeded`; a Reserva é sempre liberada, e o retry não cria segunda Reserva.
4. **Como membro, quero que um colega (ou agente em loop) não consiga prejudicar o uso de todos, para ter vazão previsível.**
   - Passar do rate limit devolve `429 rate_limited` com `retry-after`; passar do limite de simultâneos devolve `429 concurrency_limit_exceeded`; pedido barrado não consome saldo.
5. **Como membro, quero ver quanto já gastei da minha Cota e quanto minha Equipe gastou do Teto, para me planejar.**
   - `GET /v1/usage` devolve gasto, limite e percentual da Cota e do Teto da equipe no mês corrente, só do meu Tenant e do meu Usuário.
6. **Como desenvolvedor, quero chamar o modelo real da Anthropic pelo Gateway sem mudar o núcleo, para rodar a demonstração e os evals.**
   - Com chave em variável de ambiente, os aliases do Catálogo apontam para o adaptador Anthropic; sem chave, tudo opera no Simulated; o `Core` continua sem referência a pacote de provedor.

## Capabilities

### New Capabilities
- `budget-enforcement`: Reserva atômica, Liquidação, Cota, Teto da equipe, validade da Reserva, mês UTC, aviso, bloqueio e a flag `BudgetBlocking`.
- `request-throttling`: rate limit e limite de pedidos simultâneos por Usuário, e a ordem das checagens.
- `provider-resilience`: timeout, retry único, mapeamento dos erros do Provedor (`502`, `504`, `429 provider_rate_limited`) e liberação da Reserva.
- `usage-meter`: `GET /v1/usage`, com isolamento entre Tenants.
- `anthropic-provider`: adaptador da Anthropic como `IChatClient`, credencial por ambiente e ausência de chave.

### Modified Capabilities
- `gateway-messages`: o requisito "Falha do Provedor vira erro canônico" deixa de remeter retry, `provider_rate_limited` e liberação de Reserva a esta change, e passa a cobri-los (por referência a `provider-resilience`).

## Impact

- **Código:** `Orbita.Gateway.Core` (`IBudgetLedger`, opções de orçamento e limites, passos de limites, Reserva, Liquidação e compensação, novos erros canônicos com `retry-after`, decorador de resiliência do `IChatClient`), `Orbita.Gateway.Data` (implementação do ledger com SQL cru, entidades), `Orbita.Gateway.Api` (`GET /v1/usage`, headers `x-orbita-budget-warning` e `retry-after`, registro de opções e do adaptador Anthropic, validação de inicialização), `Orbita.Providers.Simulated` (falhas programáveis), novo `Orbita.Providers.Anthropic`.
- **Banco:** `db/migrations/V004__budget.sql` (Reservas, RLS, índices, privilégios). Seed sem mudança estrutural (Tetos e Cotas já existem).
- **Configuração:** seções `Orbita:Budget`, `Orbita:Limits` e `Orbita:Resilience` no `appsettings.json`; `ANTHROPIC_API_KEY` por `.env`, `.env.example` sem valor.
- **Testes:** unitários do cálculo de Reserva, percentuais e validação de configuração; integração contra Postgres real (concorrência 20 por 5 no Teto e na Cota, virada de mês, queda do Gateway, bloqueio por Equipe com dois Usuários, limites de vazão, resiliência, `GET /v1/usage`); teste genérico de isolamento cobrindo `GET /v1/usage`; teste de arquitetura (`Core` sem EF Core, Npgsql nem Anthropic).
- **Documentação:** `docs/decisoes-mva.md` (decisões novas acima), `GLOSSARY.md` (termos de limites de vazão) e `AI-LOG.md` ao fim.
- **Pontos em aberto:** ver "Open Questions" em `design.md`.
