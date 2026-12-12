# Decisões do MVA

Resumo das decisões fechadas antes das specs. Não é spec: as specs saem das changes do OpenSpec a partir deste arquivo, do `GLOSSARY.md` e dos ADRs. Se uma decisão mudar, atualize aqui primeiro.

Prioridade se o prazo apertar: Gateway, arquitetura, protótipos, roadmap.

## Stack e infraestrutura
- .NET (ASP.NET) com Microsoft.Extensions.AI; os tipos dele são usados direto como modelo canônico (ADR-001).
- Postgres com `tenant_id` em toda tabela e Row-Level Security (ADR-002). A única exceção é a própria tabela `tenants`, cuja chave já é o tenant. Migrations versionadas desde a primeira tabela.
- Docker Compose: `docker compose up` sobe Postgres e Gateway.
- Chave da Anthropic só por variável de ambiente ou `dotnet user-secrets`; nunca no repositório. Manter `.env.example` sem valores e `.env` no `.gitignore`.

## Identidade
- JWT validado por OIDC, com `Authority` e `Audience` configuráveis. No MVA o emissor é local, de desenvolvimento; trocar para Keycloak é só configuração.
- Claims: `tenant_id` e o `sub` do usuário. A equipe e o **Plano** **não** vão no token: vêm sempre do Postgres, pelo `sub`, para não ficarem desatualizados quando o admin do tenant os alterar.
- Keycloak aparece só no desenho de arquitetura (realm exportado em `infra/keycloak` se sobrar tempo).
- **Emissor de dev que imita o Keycloak:** um emissor local, ativo só em desenvolvimento (`/dev/token`), assina com chave assimétrica (RS256, nunca HS256) e publica a descoberta OIDC e o JWKS. O Gateway tem um único caminho de validação, por `Authority` e `Audience` configuráveis (`aud` = `orbita-gateway`), e nunca sabe se o emissor é local ou o Keycloak.
- Validação: assinatura, `iss`, `aud`, `exp` e `nbf`, com lista fixa de algoritmos e pequena tolerância de relógio. Só access token é aceito. Sem validador de token próprio.
- Claims padrão: `sub`, `iss`, `aud`, `exp`, `iat`, `jti` e `azp`. Claim próprio: `tenant_id`, com o nome mapeável por configuração. O tenant vem sempre do token, nunca de header ou corpo. A equipe e o **Plano** não vão no token (ficam no Postgres) e não há dado pessoal no token.
- **Frente pelo `azp` (MVA):** o claim `azp` (o `client_id` da aplicação que pediu o token) identifica a Frente. O emissor de dev recebe o `client_id` em `/dev/token` e o grava no `azp`: o Office pede o token como `orbita-office` e a CLI Dev como `orbita-dev`. O Gateway tem uma tabela em configuração `azp → Frente` (`orbita-office → Office`, `orbita-dev → Dev`). Um `azp` fora da tabela (por exemplo, o Claude Code ou o SDK chamando o Gateway direto) **é aceito**, com `frente = null` na auditoria e o rótulo `sem_frente` nas métricas (chamar o Gateway direto não é pertencer à Frente Gateway: fica sem Frente); recusar quebraria o teste de contrato com o SDK. Como o `azp` vem no token assinado, a aplicação não pode mentir sobre ele, ao contrário de um header. **Limite do MVA:** o `/dev/token` aceita qualquer `client_id`, porque é só de desenvolvimento; a garantia de não falsificável vale de verdade com o Keycloak, e o documento de arquitetura declara isso. Trocar para o Keycloak não muda o Gateway.
- O token chega por `Authorization: Bearer` e também por `x-api-key`, para o SDK oficial da Anthropic e o Claude Code funcionarem sem adaptação.
- Teste de troca de emissor: a mesma suíte roda com dois emissores de teste com `iss` e `aud` diferentes e passa nos dois sem mudar código. Prova que trocar para o Keycloak é só configuração.
- Limite do MVA: os tokens de dev têm vida longa (por exemplo, 8 horas). Chaves de API pessoais emitidas pela Órbita, ou o fluxo de dispositivo do Keycloak para a CLI e o Claude Code, ficam para a Fase 1.
- Tenants do MVA: `vertice` e `acme`. Usuários de teste: Ana (plano básico) e Bruno (plano premium), em tenants diferentes.
- **Usuário identificado pelo `sub` do token**, e o `sub` é opaco e estável, também no emissor de dev (por exemplo, um UUID fixo para a Ana), como o Keycloak emitiria. Isso importa porque a trilha de auditoria é imutável: gravar um nome hoje e um `sub` do Keycloak depois deixaria o histórico com dois formatos que não dá para corrigir.
- Tabela de usuários no Postgres com o `sub` como chave, com `tenant_id`, `team_id` e `plan_id`. O seed insere Ana e Bruno. Costura `IUserDirectory`: dado um `sub`, devolve o usuário, a equipe e o Plano.
- Usuário desconhecido (token válido, sem linha na tabela): `403 user_not_provisioned`, no MVA e na Fase 1. O Gateway não cria usuários sozinho, porque quem decide quem entra e quem gasta orçamento é o admin do tenant.

### Administração do tenant
- Dois papéis, como claim `role` no token: `member` (usa o Gateway) e `tenant_admin` (administra o próprio tenant). A operação da Órbita (criar tenants) fica fora do MVA, só com seed. **Limite do MVA:** ao contrário da equipe e do Plano, o `role` vai no token (padrão do Keycloak), então revogar um admin só vale quando o token expira (até 8 horas no emissor de dev). O documento de arquitetura declara isso; se virar problema, o papel passa a ser lido da tabela de usuários.
- A identidade fica no Keycloak (na Fase 1) e a estrutura no Postgres: equipes, Tetos, Planos e a atribuição usuário, equipe e Plano.
- **API mínima de administração no MVA**, só para `tenant_admin` e só no próprio tenant: criar e listar equipes (com Teto obrigatório), alterar o Teto, e atribuir Plano e equipe a um usuário. Sem tela. O teste genérico de isolamento cobre. Entra na change `gateway-admin`, junto com a consulta da auditoria pelo `tenant_admin`. É o primeiro corte se o prazo apertar, porque o seed já atende "orçamento por equipe".
- **Criação de usuário fora do MVA** (o seed cria Ana e Bruno). Fase 1: o `tenant_admin` cria usuários pela API de administração, que grava no Keycloak e no Postgres, com importação em lote (por exemplo, CSV) para os 1.200 usuários da Vértice. Falha em um dos dois sistemas deixa um usuário pela metade, então o design da Fase 1 prevê desfazer o passo anterior. Fase 2: tenants com SSO próprio podem ter criação no primeiro acesso, sempre em estado **pendente** e com Cota zero, até o admin atribuir equipe e Plano.
- Painel de administração (tela): Fase 2, junto com o onboarding de tenant.

## Endpoints e erros
- Entrada no formato da API da Anthropic: `/v1/messages` (com e sem streaming) e `/v1/models`.
- `/v1/models` lista só os **Aliases de modelo** permitidos pelo **Plano** do usuário.
- `GET /v1/usage` devolve o consumo do usuário autenticado: **Cota** (gasto, limite e percentual) e **Teto da equipe** (gasto e limite) no mês corrente. É a fonte do medidor de consumo do Office e do Dev. Vem na change `gateway-budget`. O painel de custo por equipe para gestão continua na Fase 1 do roadmap.
- **Consulta da auditoria pelo admin:** endpoint de leitura só para `tenant_admin`, com filtros por período, equipe, usuário e `request_id` (o caminho é definido na spec). Mostra só as linhas do próprio tenant; `request_id` de outro tenant devolve `404`. Vem na change `gateway-admin`.
- Erros: `400 unknown_model`, `400 unsupported_content`, `400 context_too_large`, `403 alias_not_allowed`, `403` para filtro explícito de equipe fora do tenant, `404` para busca por identificador de outro tenant (idêntico ao recurso inexistente), `429 budget_exceeded`, `429 provider_rate_limited`, `502 provider_error`, `503` (falha ao gravar a auditoria) e `504 provider_timeout`.
- Todo erro devolve o `request_id`.

## Modelos e catálogo
- Aliases: `orbita-economico` e `orbita-premium`.
- Adaptadores: Simulated (testes, determinístico) e Anthropic (real, opcional).
- O catálogo guarda provedor, modelo no provedor, preço por milhão de tokens (entrada e saída) e `MaxInputTokens`. Fica em configuração e é global; só a política de aliases é por tenant.
- Preço fixo no catálogo, com a data da consulta, marcado "a preencher" até a Sabrina confirmar os valores na página oficial de preços. Com preço zero o orçamento nunca bloqueia, então valores reais são obrigatórios antes da demonstração.
- **Tokens de cache:** o MVA não ativa prompt caching (`ProviderOptions` vazio). Se o provedor devolver tokens de cache mesmo assim, o núcleo cobra pelo preço de entrada (conservador) e emite um aviso em log. Preços próprios de cache entram no Catálogo na Fase 2, junto com o Catálogo em banco.
- O núcleo não referencia pacote de provedor **nem EF Core ou Npgsql** (teste de arquitetura). Cinco projetos: `Core`, `Data`, `Providers.Simulated`, `Providers.Anthropic` e `Api` (ver ADR-001, "ports and adapters leve").

## Roteamento
- Determinístico, sem chamar outro modelo.
- A rota usa só sinais do próprio pedido: vai para `orbita-premium` se o prompt estimado passar de 2.000 tokens ou se houver `tools`. Caso contrário, `orbita-economico`. O desafio pede "uma regra simples, como custo contra complexidade" e não pede Frente nem tipo de tarefa, então não há headers `x-orbita-frente` ou `x-orbita-task` no MVA. A Frente, para auditoria e métricas (não para a rota), vem do `azp` do token (ver Identidade).
- Se a regra mandar para o premium e o **Plano** do usuário não permitir, o Gateway usa o econômico, devolve o header de aviso `x-orbita-route-warning` e grava `premium_negado_por_plano` como motivo da Rota. Só o pedido com alias premium **explícito** recebe `403 alias_not_allowed`.
- O cliente pode pedir um alias explícito; vale se o **Plano** permitir, senão `403 alias_not_allowed`.
- A **Rota** guarda o motivo (por exemplo, `prompt_longo`) e vai para a auditoria.
- Pedido acima de `MaxInputTokens` do alias: `400 context_too_large`, antes de reservar orçamento.
- **Estimador de tokens único no núcleo:** caracteres do texto já mascarado divididos por 3, arredondado para cima; o divisor fica em configuração. A mesma função serve a rota (2.000 tokens), a Reserva e o `MaxInputTokens`. Superestimar é seguro, porque a Liquidação devolve a diferença. Estimador por família de modelo fica na Fase 2 (Foundry).

## Plano, cota e orçamento
- **Plano** (básico, premium) define a **Cota** mensal em USD e os **Aliases de modelo** permitidos; é atribuído por **Usuário**.
- Planos e atribuição ficam em tabela no Postgres, por tenant, com seed para os dois tenants. O admin do tenant altera por API (ver "Administração do tenant" na seção Identidade).
- Toda **Equipe** tem um **Teto da equipe** obrigatório (o desafio pede "orçamento mensal por equipe"); o **Plano** é a camada extra por **Usuário**. O seed define o teto das equipes dos dois tenants, e criar uma equipe sem teto é erro de validação.
- Os testes e a demonstração mostram o bloqueio por equipe de forma explícita: dois usuários da mesma equipe esgotam o teto juntos, mesmo com **Cota** individual sobrando.
- A **Reserva** precisa caber na **Cota** e no **Teto da equipe**. Reserva e **Liquidação** são transacionais no banco.
- **Reserva atômica sob concorrência:** na mesma transação, o Gateway trava a linha de saldo da equipe (`SELECT ... FOR UPDATE`), soma as Reservas vigentes (as vencidas são ignoradas), confere a **Cota** e o **Teto da equipe** e insere a Reserva. Se não couber em um dos dois, a transação é desfeita e o pedido recebe `429 budget_exceeded`, sem sobrar Reserva pela metade. Ler o saldo e escrever depois, em passos separados, é proibido: dois pedidos simultâneos passariam juntos pela checagem e estourariam o Teto. Com EF Core, o trecho crítico usa SQL cru (`ExecuteSqlInterpolatedAsync` ou equivalente), porque o LINQ não expressa `FOR UPDATE`; o padrão "carregar a entidade, alterar e `SaveChanges`" não é usado na Reserva. O `set_config` do `tenant_id` fica na mesma transação (ADR-002).
- **Teste de concorrência da Reserva:** 20 pedidos paralelos disputam um saldo que comporta 5, e o resultado correto é exatamente 5 aceitos e 15 com `429`, tanto no Teto da equipe quanto na Cota. Roda contra Postgres real (por exemplo, Testcontainers), porque InMemory e SQLite não reproduzem o bloqueio de linha nem o RLS.
- Reserva = tokens de entrada estimados + `max_tokens` de saída, pelos preços do catálogo. A Liquidação usa o custo real e devolve a diferença.
- Aviso a 80% do limite mais próximo: a resposta segue, com o header `x-orbita-budget-warning`. Bloqueio quando a Reserva passaria de 100%: `429 budget_exceeded`, sem chamar o provedor.
- **80% e 100% são escolhas nossas, não do desafio.** O desafio só pede "orçamento mensal por equipe, com aviso e bloqueio", sem percentual, e em custo (não em tokens). Os dois percentuais ficam em configuração, e a apresentação diz que são hipóteses.
- O mês reinicia no dia 1 às 00:00 UTC.
- **Reserva que cruza a virada do mês:** a Reserva e a sua Liquidação contam no mês em que a Reserva foi criada. O gasto não migra de mês, e o teste fica determinístico (por exemplo, Reserva em 31/12 às 23:59:58 UTC, Liquidação em 01/01).
- Erro do provedor libera a Reserva.
- **Resiliência frente ao provedor (MVA):** timeout por chamada (no stream, o tempo total até o fim), em configuração; no máximo 1 retry com backoff (respeitando o `retry-after-ms` ou o `retry-after` do provedor, até um teto em configuração), só para erro de conexão, `429` ou `5xx` do provedor e **só antes do primeiro byte do stream**; depois disso o erro segue o fluxo de stream interrompido. Falha após o retry devolve `502 provider_error`, `504 provider_timeout` ou, se o esgotamento for por `429` do provedor, `429 provider_rate_limited` com `retry-after` (distinto do `429 budget_exceeded`, para o cliente não confundir cota esgotada com limite passageiro do provedor). Em todos os casos libera a Reserva e grava o status `erro` na auditoria. O retry reaproveita a mesma Reserva e nunca cria uma segunda. Circuit breaker e failover entre provedores ficam na Fase 3, porque só compensam com mais de um provedor por alias.
- Toda **Reserva** tem validade (por exemplo, 5 minutos, em configuração). A validade é sempre maior que o timeout total da chamada ao provedor (stream inteiro) mais uma margem, e a configuração é validada na inicialização: se o stream pudesse durar mais que a Reserva, o saldo seria liberado no meio do pedido e outro pedido gastaria o mesmo valor. Ao calcular o saldo disponível, uma Reserva vencida é ignorada. Assim uma queda do Gateway entre a Reserva e a **Liquidação** não trava o saldo da equipe, e não há rotina em segundo plano: o Gateway continua sem estado.
- Se o cliente cancelar ou o provedor cortar o stream no meio, o Gateway liquida pelo uso informado. Se não houver uso, estima pelos tokens já emitidos, libera o resto da Reserva e grava o status `interrompido` na auditoria.
- Um teste derruba o stream no meio e confere que o saldo da Cota e do Teto da equipe volta ao valor correto. Outro simula a queda do Gateway com uma Reserva pendente e confere que ela vence e libera o saldo.

## Mascaramento (PII e segredos)
- Detecta CPF, e-mail e segredos comuns de código (`AKIA...`, `sk-...`, `-----BEGIN ... PRIVATE KEY-----`, `password=`).
- CPF **formatado** (`123.456.789-00`) é mascarado sempre, sem validar os dígitos verificadores. CPF **só com dígitos** (`12345678900`) é mascarado apenas se os dígitos verificadores forem válidos, porque 11 dígitos soltos podem ser telefone ou outro código. Mascarar a mais é mais seguro que mascarar a menos, e o exemplo mais comum de demonstração (CPF inventado, formatado) não pode passar sem máscara. O desafio só pede "mascarar dados pessoais (CPF e e-mail)", sem exigir validação de dígitos.
- O teste de PII cobre três casos: formatado com dígito inválido (mascara), só dígitos válidos (mascara) e só dígitos inválidos (não mascara).
- Cada ocorrência vira um token estável dentro do pedido (`[CPF_1]`, `[EMAIL_1]`). O mapa fica só em memória durante o pedido.
- O Gateway desfaz a troca na resposta **sem streaming**. Vale para qualquer provedor e não é opcional por tenant.
- **No streaming, o MVA só mascara a ida, sem restaurar a volta.** Um token como `[CPF_1]` pode chegar partido em dois pedaços, e restaurar exige um buffer cujas bordas custam tempo de teste. O desafio só pede "mascarar dados pessoais antes de enviar o pedido ao modelo", e a restauração foi acréscimo nosso. O Office e a CLI Dev usam resposta sem streaming, então a restauração aparece nos dois fluxos. Esse limite aparece de forma explícita no documento de arquitetura. A restauração no streaming, com buffer de tokens partidos, fica para a Fase 1.
- O mascaramento de segredos fica atrás de feature flag.
- Blocos que não sejam texto (imagem, documento em base64): `400 unsupported_content`.

## Trilha de auditoria
- Uma linha por pedido, só insert (sem update nem delete na aplicação).
- **Imutabilidade garantida pelo banco, não por convenção (MVA; ADR-004):**
  - Dois papéis: o **dono** das tabelas roda só as migrations (nunca em runtime), e o papel da **aplicação** não é dono. Se a aplicação fosse dona, poderia dar `GRANT` a si mesma e desfazer o `REVOKE`.
  - O papel da aplicação tem só `INSERT` e `SELECT` na tabela de auditoria. `UPDATE`, `DELETE` e `TRUNCATE` são revogados (`TRUNCATE` é privilégio separado de `DELETE` e não passa por RLS).
  - Trigger `BEFORE UPDATE OR DELETE` (por linha) e `BEFORE TRUNCATE` (por comando) que levantam exceção: segunda barreira, que vale também para quem tem privilégio. O dono da tabela ainda consegue desabilitá-la, por isso o papel dono não é usado em runtime.
  - RLS com política só para `SELECT` e `INSERT`; sem política de `UPDATE` e `DELETE`, o comando é negado. Isso fica explícito na migration e coberto por teste.
  - Teste de integração: com o papel da aplicação, `UPDATE`, `DELETE` e `TRUNCATE` falham. Com o papel dono, o trigger também bloqueia.
  - **Limite declarado no documento de arquitetura:** superusuário e DBA continuam podendo alterar a tabela, e o banco sozinho não detecta isso. A auditoria do MVA é imutável para a aplicação, não à prova de adulteração por quem administra o banco. Cópia externa e prova de adulteração ficam na Fase 1.
- Campos: `request_id`, `tenant_id`, `team_id`, `user_id`, frente (do `azp`; `null` se a aplicação não estiver na tabela), `timestamp`, alias, provedor, modelo no provedor, motivo da rota, `tokens_in`, `tokens_out`, custo, status (ok, bloqueado, erro, interrompido) e contagem de ocorrências mascaradas por tipo.
- **Quais pedidos geram linha:** todo pedido que passou pela autenticação e tem `tenant_id`, inclusive os bloqueados e os `400`. `team_id` e `user_id` são anuláveis (por exemplo, no `403 user_not_provisioned`). O `401` não tem tenant, então não é auditado: vira métrica e log estruturado, sem conteúdo.
- **Falha na gravação da auditoria.** A linha é gravada uma única vez, depois do desfecho do pedido (a tabela só aceita insert, então não dá para gravar antes e completar depois). A **Liquidação** e a linha de auditoria entram na **mesma transação**.
  - **Pedido bloqueado** (`400`, `403`, `429`): se o insert falhar, o pedido falha com `503` (falha fechada), e o provedor nunca foi chamado.
  - **Pedido já atendido pelo provedor:** se o insert falhar, o Gateway tenta mais uma vez. Persistindo a falha, devolve a resposta, a Reserva vence sozinha e libera o saldo, e o Gateway grava um registro de contingência no log estruturado (só metadados, sem conteúdo) e dispara um alerta. O custo desse pedido fica sem registro na trilha; perder uma resposta já paga seria pior.
- O conteúdo do prompt e da resposta nunca é gravado.
- `timestamp` na chave primária; índice `(tenant_id, timestamp)`.
- Consulta por tenant; o admin do tenant vê só as linhas dele.

## Isolamento entre tenants
- Testado em API e em banco (RLS).
- **O RLS não pode ser burlado** (detalhes no ADR-002): `tenant_id` definido por `set_config('app.tenant_id', ..., true)` dentro da transação de cada pedido, para não vazar entre pedidos no pool de conexões; papel da aplicação sem ser dono das tabelas nem superusuário; `FORCE ROW LEVEL SECURITY` em todas as tabelas; teste de banco com conexão sem `tenant_id` (zero linhas) e com conexão reaproveitada (não enxerga o tenant anterior).
- Acesso a dado de outro tenant devolve uma resposta **idêntica** à de um recurso inexistente, para não confirmar que o recurso existe. Busca por identificador (por exemplo, um `request_id` da auditoria) devolve `404`. Filtro explícito por equipe fora do tenant devolve `403`, o mesmo `403` para uma equipe que não existe. `403` com recurso visível (falta de permissão dentro do mesmo tenant) continua válido.
- A resposta traz o `request_id`. O motivo real (`cross_tenant_access` ou `not_found`) vai só para a observabilidade interna: log estruturado em nível de aviso, correlacionado ao trace do OpenTelemetry, com `request_id`, `tenant_id` e `user_id` de quem chamou, endpoint e identificador pedido; atributos no trace; e um contador de acessos negados por motivo, para alertar sobre varredura de identificadores. Só a operação vê esses registros, nunca o admin do tenant. Nenhum dado do outro tenant nem conteúdo de prompt entra no log. Traces podem ser amostrados, então o log e a métrica são os registros confiáveis.
- Os testes de isolamento cobrem os dois casos: conferem que as respostas são indistinguíveis e que o log tem o motivo real.
- Fora do MVA (Fase 1): guardar as tentativas negadas como eventos de segurança na trilha de auditoria, para consulta e retenção.

## Preparação para escalar (Fase 1 do roadmap)
- Gateway sem estado: nada de contador ou cache em memória entre pedidos.
- Costuras (interfaces): `IChatClient` por provedor, `IBudgetLedger` (Reserve, Settle com a auditoria na mesma transação, Release), `ICatalogStore` e `IUserDirectory`. A auditoria não é porta separada (ADR-004). `IFeatureFlags` sai do MVA (ver "Corte do prazo").
- OpenTelemetry (traces e métricas de custo, tokens e latência por tenant) e logs estruturados com `request_id`, `tenant_id`, `team_id` e `user_id`.
- **Painel de observabilidade do MVA: Aspire Dashboard**, como um container no `docker compose`, recebendo o OTLP do Gateway. Deixa a observabilidade visível na demonstração. É um painel de desenvolvimento: guarda tudo em memória (reiniciar apaga os dados), não tem alertas e mostra todos os tenants juntos (visão de operação, só com dados sintéticos). A imagem e as portas devem ser conferidas na documentação ao montar o compose.
- Rótulos de métrica (o limite é a cardinalidade, cada combinação de rótulos vira uma série guardada): `tenant_id`, `team_id` e `frente` (3 valores mais `sem_frente`, baixa cardinalidade) em todas as métricas de custo e tokens. `user_id` é permitido **só na métrica de custo** no MVA, porque são poucos usuários de teste e isso mostra o consumo por usuário na demonstração. `request_id` **nunca** entra em métrica (sem limite de valores); fica no log e no trace. Na Fase 1, o consumo por usuário migra para consultas sobre a trilha de auditoria (que já guarda `user_id`, tokens e custo por pedido), e o `user_id` sai das métricas se o número de séries crescer. Não ativar captura de corpo de requisição ou resposta na instrumentação: o conteúdo nunca entra em log ou trace.
- Como o Gateway fala OTLP, trocar o painel é mudar o endpoint, sem tocar no código. O painel de custo para gestão, com persistência e alertas (Grafana), fica na Fase 1 do roadmap; o Grafana já no MVA fica fora de escopo, porque o desafio não pede dashboard e o tempo é melhor gasto no Gateway.
- 12-factor (configuração por variáveis de ambiente), `/health/live` e `/health/ready`.
- **Métrica de retries do cliente (MVA):** contador de pedidos com `x-stainless-retry-count` maior que 0, com rótulo `frente`. É a evidência para o gatilho da idempotência na Fase 1; sem rótulo `user_id`. Cobre só os clientes que usam o SDK: o Office em JavaScript puro não envia o header e fica fora da medição.
- CI roda os testes e o teste de arquitetura a cada commit.
- Feature flags no mínimo: só a costura `IFeatureFlags` e duas flags simples em configuração (Microsoft.FeatureManagement): bloqueio de orçamento contra só aviso, e mascaramento de segredos. O modo "mesmo formato" nasce como flag só se o teste com o Claude Code falhar. O filtro por tenant e plano fica como reforço (Fase 1 do roadmap), para o MVA mostrar o que foi deixado simples de propósito.
- Fora do MVA: Kubernetes, fila de mensagens, Redis, banco por tenant, painel de administração.
- **Também fora do MVA, como reforço no ADR-001:** limite de pedidos simultâneos por Usuário e rate limit por Tenant. O orçamento já limita o gasto, mas não a vazão.
- **Idempotência: fora do MVA, planejada para a Fase 1.** No MVA é **limite conhecido**: um cliente que repete um pedido por timeout é cobrado duas vezes, e o documento de arquitetura declara isso. O desenho já fica escrito no documento de arquitetura como exemplo de "simples de propósito": header `Idempotency-Key` opcional (os clientes padrão, como o SDK e o Claude Code, não o enviam), escopo por tenant e usuário; tabela com RLS e validade configurável (por exemplo, 24 horas, vencida ignorada na leitura); registro da chave na mesma transação da Reserva (`INSERT ... ON CONFLICT DO NOTHING`); repetição com o original em andamento devolve `409 request_in_progress`, com o original concluído devolve `409 request_already_processed` (com o `request_id` original) e com corpo diferente devolve `422 idempotency_key_reused`; hash calculado sobre o corpo já mascarado, e só o hash é gravado. Sem reenviar a resposta, porque guardá-la viola a regra de nunca gravar conteúdo. O reenvio da resposta fica para a Fase 2, junto com uma decisão sobre conteúdo (por exemplo, cifrado por tenant e com retenção curta).

## Testes e evals
- Comportamento determinístico (PII, rota, cota, teto, isolamento, auditoria, erros) = testes unitários, de integração (parametrizados por catálogo simulado) e de arquitetura. Rodam no CI com o adaptador Simulated.
- Teste de contrato: SDK oficial da Anthropic para C# apontado para o Gateway, com e sem streaming.
- Teste genérico de isolamento: percorre os endpoints autenticados e confere que um usuário de um tenant nunca recebe dados de outro. É a garantia automatizada da regra "todo endpoint que lê dados de tenant tem cenário de isolamento" (`config.yaml`) e cobre inclusive o `GET /v1/usage`.
- Evals = cerca de 10 casos de qualidade avaliados por um modelo juiz (LLM-as-a-judge), com rubrica, nota de 1 a 5 e justificativa, `temperature` 0. O juiz usa um alias diferente do avaliado.
- Os evals rodam sob demanda, com a chave real da Anthropic, passando pelo Gateway numa equipe `evals`. Gate: nota média de pelo menos 4 e 90% dos casos com nota de 3 ou mais, em N execuções por caso.
- Casos de exemplo: resumo do Office preserva os fatos e não inventa; CPF e e-mail reidentificados corretamente; review do Dev aponta o problema real do diff; o econômico basta para um prompt simples.
- Resultados salvos em `docs/`.

## Protótipos
- **Dev:** CLI em .NET, com o SDK oficial da Anthropic apontado para o Gateway. Fluxo: revisar um diff (`orbita review --diff HEAD~1 --context src/...`). No MVA, anexa arquivos do repositório como contexto de texto com `--context <arquivo>` (repetível), recusa binários e informa o limite `MaxInputTokens`. Mostra o medidor de consumo (Cota e Teto da equipe, lidos de `GET /v1/usage`) ao fim de cada resposta e no comando `orbita usage`. Fica como melhoria se sobrar tempo: pastas, respeito ao `.gitignore` e tokens e custo estimados antes de enviar. Fica em `agents/`. O fluxo de revisão é um **agente** definido por um arquivo simples (instruções e alias de modelo), sem registro nem catálogo, para mostrar o conceito do ADR-003 sem a governança de agentes.
- **Office:** página HTML e JS estática servida pelo Gateway, sem framework. Fluxo: resumir uma ata ou documento com dados pessoais. Anexa `.txt`, `.md` e `.csv` até 200 KB, com o texto extraído no navegador. Seletor de usuário de teste e medidor de consumo (Cota e Teto da equipe, lidos de `GET /v1/usage`). Fica em `web/office/`. `.docx` só se sobrar tempo; PDF, imagem e `.xlsx` ficam no roadmap.
- Cada protótipo entrega o fluxo de ponta a ponta (diagrama) e uma nota de uma linha com o porquê da escolha. Fluxos em `docs/flows/`.

## Arquitetura e roadmap
- Plataforma comum (identidade, tenants e planos, Gateway, observabilidade, evals) mais as Frentes específicas; **Agente** como unidade publicável (ADR-003).
- Tabela de reforços do MVA para 20 clientes, no formato do ADR-001, com mais quatro linhas: auditoria (particionar acima de 100 milhões de linhas), orçamento (cache de contadores quando o p95 da reserva passar de 50 ms), Gateway (escala horizontal no primeiro SLA contratado) e Keycloak (realm por tenant no primeiro cliente com SSO próprio).
- Roadmap de 12 meses em 5 fases:
  - **Fase 0 (semana 1):** o desafio.
  - **Fase 1 (meses 1 a 3):** piloto interno na Vértice, com Keycloak real, OpenTelemetry e painéis de custo em Grafana (persistência, retenção e alertas, no lugar do Aspire Dashboard do MVA), Office e Dev em beta, evals no processo de release, criação de usuários pelo `tenant_admin` (Keycloak e Postgres) com importação em lote. **Conformidade (LGPD):** RIPD, base legal, política de retenção da auditoria e verificação do contrato de tratamento de dados com o provedor (a API da Anthropic é transferência internacional de dados). A partir da Fase 2, o contrato e a base de transferência passam a ser com a Microsoft (Foundry), conforme o tipo de hospedagem, a confirmar. **Auditoria à prova de adulteração:** cópia externa com bloqueio de escrita (por exemplo, armazenamento de objetos com retenção travada), fora do alcance de superusuário e DBA do banco, e prova de adulteração por checkpoints periódicos assinados por lote (não uma cadeia de hash por linha, que serializaria os inserts de cada tenant e conflitaria com a vazão e com a Reserva atômica). **Expurgo e LGPD:** a política de retenção define o caminho privilegiado de expurgo (papel próprio, separado dos papéis da aplicação e das migrations, e o próprio expurgo registrado), para conciliar "imutável" com exportar e apagar por tenant (Fase 2). **Idempotência:** implementar o desenho descrito em "Preparação para escalar" (header `Idempotency-Key` opcional, `409` e `422`, sem reenviar a resposta), com a taxa de retries do MVA como evidência, antes do faturamento por uso da Fase 2.
  - **Fase 2 (meses 4 a 6):** 3 a 5 clientes externos, com onboarding de tenant, painel de administração, catálogo e planos no banco, BYOK, faturamento por uso e criação de usuário no primeiro acesso para tenants com SSO próprio (estado pendente, Cota zero). **Conformidade (LGPD):** contrato de tratamento de dados com cada tenant e verificação do contrato com a Microsoft (Foundry), direitos do titular (exportar e apagar por tenant) e retenção configurável.
  - **Fase 3 (meses 7 a 9):** caminho para 20 clientes, com failover entre provedores, agentes publicáveis e auditoria exportável. **Conformidade:** SOC 2.
  - **Fase 4 (meses 10 a 12):** produto vendável, com precificação, SLA, entrada no formato OpenAI e residência de dados por tenant e região.
  - **Evolução do roteamento:** a Frente já vem do `azp` no MVA (emissor de dev); na Fase 1, o mesmo claim passa a vir do `client_id` da aplicação no Keycloak, onde de fato não é falsificável. Na Fase 2, políticas de rota por tenant e por Frente, guardadas no catálogo em banco. Na Fase 3, roteamento por tipo de tarefa ou por um classificador de complexidade com um modelo pequeno.
  - **Evolução dos provedores (Microsoft Foundry, premissa da Fase 2):** a partir da Fase 2, os modelos ficam hospedados no Foundry, com hospedagem **Azure** (não a hospedada pela Anthropic, cujo processamento pode ocorrer fora da região Azure escolhida) por padrão, por causa da residência de dados (geografia ou Data Zone; a residência por tenant e região é da Fase 4); o MVA e a Fase 1 seguem na Anthropic direta. Adaptador `Orbita.Providers.Foundry` para servir modelos de vários vendors (OpenAI, Anthropic, DeepSeek) sem tocar no núcleo, por configuração do catálogo. Lacunas a tratar no adaptador e no catálogo, conferindo a documentação do Foundry na época: credenciais por identidade gerenciada (não só chave de API), estimador de tokens por família de modelo, opções específicas de cada vendor (`ProviderOptions`), streaming com tools entre vendors, mapeamento de erros de filtro de conteúdo e de cota, e escolha de provedor por tenant e região (catálogo em banco e residência de dados). O catálogo em banco passa a guardar também o deployment, o tipo de hospedagem e a cota (TPM e RPM) de cada deployment, porque `429` do provedor é rotina no Foundry (cota por deployment, rajadas curtas e redução temporária no pay-as-you-go). **A confirmar com a Microsoft antes de afirmar no documento:** residência de dados e retenção por tipo de hospedagem, e se há suporte a chave de idempotência (a documentação consultada não mostrou). O failover entre provedores continua na Fase 3.
  - **Evolução dos agentes e skills (fora do MVA, o desafio não exige catálogo nem governança de agentes):** Fase 1, agentes do Dev em beta definidos por arquivos no repositório, para o piloto interno. Fase 2, lista de agentes permitidos por tenant, como a dos aliases. Fase 3, catálogo, versionamento e governança de agentes publicáveis (ADR-003). Fora do ano: marketplace público de agentes. O catálogo de agentes do deck de visão de produto (slide 19) é referência de produto, não requisito do desafio.
  - **Evolução do orçamento (inspirada no deck de visão de produto, slide 18):** na Fase 2, **limite diário** além do mensal que o desafio pede, e **cache de respostas** para economizar tokens. A decisão final do cache fica entre a Fase 2 e a 3, conforme o volume de pedidos repetidos medido no piloto.
  - **Ideia futura (sem fase definida):** degradação por orçamento. Perto do limite, o Gateway roteia para o modelo mais barato em vez de só avisar e depois bloquear. O desafio não pede isso.
  - **LGPD vale desde o piloto**, porque a Vértice já trata dados pessoais de brasileiros. No MVA ficam só os controles técnicos (mascaramento, auditoria sem conteúdo, isolamento por tenant). Política de retenção, RIPD e contrato com o provedor ficam fora do MVA, por causa do prazo de 1 semana, e o documento de arquitetura declara esses limites.
  - **Gatilho para contratar SRE ou segurança:** primeiro SLA contratado, primeiro questionário de segurança de um cliente, ou SOC 2. A LGPD não é gatilho.

### Critérios de passagem entre fases
Cada fase só termina quando o critério abaixo é atendido. As métricas são observáveis e os valores são **hipóteses**: o primeiro piloto calibra os limites, e o documento do roadmap deve dizer isso. Cada critério liga uma métrica técnica a uma de uso, como o deck de visão de produto faz por fase (agentes criados, horas economizadas, ROI por área).

| Passagem | Critério |
|---|---|
| **0 para 1** | Gateway com testes passando, evals rodados, protótipos Office e Dev demonstráveis, arquitetura e roadmap entregues |
| **1 para 2** | Piloto na Vértice com uso recorrente (por exemplo, a maioria dos usuários do piloto ativa por 4 semanas seguidas), custo por usuário medido, Keycloak real, RIPD concluído, idempotência implementada e nenhum incidente de vazamento entre tenants |
| **2 para 3** | 3 a 5 clientes externos em produção, onboarding de tenant sem intervenção manual, contrato de tratamento de dados com cada um, e o primeiro SLA ou questionário de segurança respondido |
| **3 para 4** | Perto de 20 clientes, failover entre provedores testado, auditoria exportável e SOC 2 em andamento |

### Trilhas por fase (arquitetura, engenharia, time)
Cada fase do roadmap traz três linhas fixas, ligadas aos sinais da tabela de reforços. Os números de time são hipóteses e o roadmap deve dizer isso. Processo (CD, ambientes, revisão de código, SLOs, backup) fica fora do MVA por causa do prazo de 1 semana e entra a partir da Fase 1.

| Fase | Arquitetura | Engenharia | Time |
|---|---|---|---|
| **1** | Keycloak real; OpenTelemetry e painéis de custo; auditoria com cópia externa e prova de adulteração; idempotência | CD com homologação e produção, revisão de código obrigatória, SLOs iniciais, evals no release | TL (hands-on, cerca de 70% em código) e PO. O CI e os evals são o segundo revisor |
| **2** | Catálogo e planos no banco; BYOK; filtro de feature flags por tenant e plano; adaptador Foundry com hospedagem Azure | Alertas e plantão, backup e restauração, gestão e rotação de segredos | 1º contratado: engenheiro sênior de plataforma (segundo revisor, divide o plantão). Solutions engineer se houver mais de 2 tenants novos por mês. O TL cai para cerca de 50% em código |
| **3** | Failover entre provedores; particionar auditoria; cache de orçamento com reconciliação; agentes publicáveis | Testes de carga, testes de segurança, política de dívida técnica | Engenheiro de front/produto e engenheiro de IA/qualidade. Divisão por Frente perto de 6 a 8 pessoas. O TL cai para cerca de 30% em código |
| **4** | Realm por tenant; residência de dados por tenant e região; entrada no formato OpenAI | SLA, recuperação de desastre, certificações | SRE ou segurança (gatilhos acima). O TL cai para cerca de 20% em código |

**Regras do TL hands-on:**
- Depois da Fase 2 o TL não aprova sozinho código dos caminhos críticos (orçamento, isolamento de tenant, PII).
- Os ADRs passam por revisão externa antes de virarem decisão.
- A contratação segue o perfil de quem sabe revisar specs, testes e evals, e não só escrever código.
  - **Fora de escopo no ano:** fine-tuning, on-premises e marketplace público de agentes.
  - **O que muda a ordem:** uma exigência de residência de dados antes da Fase 2 antecipa o Foundry (hospedagem Azure) para a Fase 1; um incidente de indisponibilidade antecipa o failover entre provedores (e, se preciso, o Bedrock) para a Fase 2.

## Corte do prazo (entrega em 14/12, 10h)
Decisão de 12/12: com cerca de 40 horas, o MVA entrega só o que o desafio exige. Os itens abaixo continuam descritos neste arquivo como desenho e roadmap, mas **não são construídos**; o documento de arquitetura os lista em "fora do MVA e por quê", como entrega parcial documentada.
- **Não construir:** OpenTelemetry, métricas por Frente e Aspire Dashboard; feature flags (`IFeatureFlags`); emissor OIDC completo (descoberta e JWKS); streaming no Gateway; teste de contrato com o SDK oficial; change `gateway-admin`.
- **Simplificar:** o `/dev/token` gera um JWT RS256 de teste e o Gateway o valida por chave configurada (`Authority` e `Audience` continuam configuráveis). O CLI Dev fala com o Gateway sem streaming. Evals enxutos (5 a 6 casos).
- **Manter:** dois tenants com RLS, rota entre dois aliases, Teto da equipe com aviso e bloqueio, Reserva atômica, auditoria só de insert, PII (CPF e e-mail), testes automatizados e evals.
- **Execução e entrega:** tudo roda por `docker compose` (serviços `postgres`, `migrate`, `gateway` com o Office estático, e perfis `tests`, `evals` e `dev-cli`); o avaliador roda a aplicação e os testes só com Docker, exceto os evals, que dependem de chave. A `ANTHROPIC_API_KEY` entra só pelo `.env`; sem ela, tudo opera no Simulated. Entrega por repositório no GitHub, com `README.md`, mais um zip de reserva. Os testes de integração rodam no serviço `tests` contra o `postgres` do compose, sem Testcontainers.
- **Ordem:** changes 1 a 4 propostas juntas e revisadas de uma vez; documentos de arquitetura e roadmap depois da change 3; `docs/apresentacao.md` (roteiro de 20 minutos) por último.

## Changes do OpenSpec, em ordem
1. `gateway-core-tenancy`: `/v1/messages`, `/v1/models`, autenticação OIDC (com o `/dev/token` e o `azp` → Frente), tenants, equipes, Planos e usuários (estrutura e seed: Plano com os aliases permitidos, usuário com equipe e Plano, `IUserDirectory`), catálogo, pipeline, Simulated, Postgres com RLS, OpenTelemetry (com o rótulo `frente` e a métrica de retries), health, feature flags.
2. `gateway-routing` (rota, estimador de tokens, `premium_negado_por_plano`, `context_too_large`)
3. `gateway-budget` (Cota, Teto da equipe, Reserva atômica e Liquidação, resiliência frente ao provedor, `GET /v1/usage`)
4. `gateway-audit-pii` (auditoria imutável do ADR-004, com a Liquidação e a linha de auditoria na mesma transação; PII e segredos)
5. `gateway-admin` (API de administração do tenant e consulta da auditoria; primeiro corte se o prazo apertar)
6. `quality-evals` (testes de arquitetura e evals com juiz)
7. `proto-dev-cli`
8. `proto-office-web`

Arquitetura, roadmap, fluxos, `AI-LOG.md` e `README.md` são documentos em `docs/` e na raiz, fora do OpenSpec. Cada change termina com a atualização do `AI-LOG.md`.
