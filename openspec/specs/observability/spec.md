# observability Specification

## Purpose

Define a telemetria do Gateway: as métricas de custo, tokens, latência e retries por Tenant, Equipe e Frente, os traces e logs correlacionados, o contador de contingência da auditoria e o painel do MVA. Atende às histórias 1 a 5 da proposta.

## Requirements

### Requirement: Métricas de custo, tokens e Pedidos por Tenant, Equipe e Frente
Atende à história 1. Ao fechar cada Pedido autenticado, o Gateway SHALL registrar: a contagem de Pedidos com o rótulo `status` (`ok`, `bloqueado` ou `erro`, o mesmo da auditoria), os tokens de entrada e de saída (rótulo `direction`) quando houver uso, e o custo em USD quando o Pedido terminar `ok`. Toda métrica de custo e de tokens SHALL ter os rótulos `tenant_id`, `team_id` e `frente`. Sem Frente, `frente` SHALL ser `sem_frente`; sem Equipe resolvida (Pedido recusado antes do Usuário), `team_id` SHALL ser `sem_equipe`. O custo SHALL ser o calculado pelo núcleo com o preço do Catálogo, o mesmo da auditoria. O `status` SHALL seguir a auditoria e as decisões de `docs/decisoes-mva.md`: `bloqueado` é todo `400`, `403` e `429` que não seja do Provedor (inclusive `400 invalid_request`), e `erro` é `5xx`, `429 provider_rate_limited` e cancelamento.

#### Scenario: Pedido ok
- **GIVEN** Ana (Tenant `vertice`, Frente Office) e o Simulated devolvendo 10 tokens de entrada e 20 de saída
- **WHEN** ela envia um Pedido que termina `200`
- **THEN** a contagem de Pedidos `ok` sobe 1, os tokens somam 10 (entrada) e 20 (saída), e o custo soma o valor da auditoria, todos com `tenant_id` `vertice`, o `team_id` dela e `frente` `Office`

#### Scenario: Sem Frente
- **GIVEN** um token com `azp` fora da tabela de Frentes
- **WHEN** o Pedido termina `200`
- **THEN** as métricas trazem `frente` `sem_frente`

#### Scenario: Pedido bloqueado não tem tokens nem custo
- **GIVEN** uma Equipe com o Teto esgotado
- **WHEN** o Pedido recebe `429 budget_exceeded`
- **THEN** a contagem com `status` `bloqueado` sobe 1 e nenhuma métrica de tokens ou custo é registrada para ele

#### Scenario: Usuário não provisionado
- **GIVEN** um `sub` que o Tenant não conhece
- **WHEN** o Pedido recebe `403 user_not_provisioned`
- **THEN** a contagem tem `team_id` `sem_equipe` e o `tenant_id` do token

#### Scenario: Isolamento entre Tenants
- **GIVEN** Ana (`vertice`) e Bruno (`acme`) fazendo um Pedido cada
- **WHEN** as métricas são lidas
- **THEN** cada medição traz só o `tenant_id` de quem fez o Pedido, e os valores de um não somam nos do outro

### Requirement: Cardinalidade controlada
Atende à história 1. O `user_id` SHALL ser rótulo só da métrica de custo. O `request_id` SHALL NOT ser rótulo de nenhuma métrica. Os rótulos de cada métrica SHALL pertencer a um conjunto fixo e documentado; o `error_code` SHALL NOT ser rótulo de métrica (fica no trace e no log).

#### Scenario: user_id só no custo
- **WHEN** um Pedido `ok` é fechado
- **THEN** só a medição de custo traz `user_id`; Pedidos, tokens, latência e retries não

#### Scenario: Sem request_id em métrica
- **WHEN** dois Pedidos distintos são fechados
- **THEN** nenhuma medição de nenhuma métrica traz `request_id`, e os dois Pedidos do mesmo Usuário caem na mesma série

### Requirement: Latência do Pedido
Atende à história 1. O Gateway SHALL registrar a duração do Pedido (do recebimento ao fechamento, em segundos) em um histograma com os rótulos `tenant_id`, `team_id`, `frente` e `status`, inclusive nos Pedidos que terminam em erro ou bloqueio.

#### Scenario: Pedido com erro tem latência
- **GIVEN** o Provedor devolvendo `504`
- **WHEN** o Pedido termina com `status` `erro`
- **THEN** o histograma recebe uma medição com `status` `erro`

#### Scenario: Pedido cancelado
- **WHEN** o cliente cancela o Pedido
- **THEN** o histograma recebe uma medição com `status` `erro`

### Requirement: Retries do cliente
Atende à história 4. O Gateway SHALL contar os Pedidos autenticados cujo header `x-stainless-retry-count` é só dígitos decimais, sem sinal nem espaço, de valor maior que 0, com o rótulo `frente` e sem `user_id`. O valor 0, a ausência do header e um valor que não seja só dígitos (por exemplo `abc`, `+2`, ` 2`, negativo ou grande demais) SHALL NOT incrementar o contador nem alterar o resultado do Pedido.

#### Scenario: Pedido repetido pelo SDK
- **GIVEN** um Pedido da Frente Dev com `x-stainless-retry-count: 2`
- **WHEN** ele é recebido
- **THEN** o contador de retries sobe 1 com `frente` `Dev`

#### Scenario: Primeira tentativa e valor inválido
- **WHEN** chegam Pedidos com `x-stainless-retry-count: 0`, sem o header e com `x-stainless-retry-count: abc`
- **THEN** o contador não muda e os três Pedidos são atendidos normalmente

### Requirement: Contador de contingência da auditoria
Atende à história 3. Cada vez que o Gateway registrar o log `audit_contingency` (a linha de auditoria e a Liquidação falharam juntas e o Provedor foi chamado), SHALL incrementar um contador com o rótulo `tenant_id`, uma vez por Pedido. O log SHALL continuar com o mesmo conteúdo, só metadados. O Pedido bloqueado cuja gravação falha (`503 audit_unavailable`) não é contingência e SHALL NOT incrementar o contador.

#### Scenario: Falha persistente na gravação
- **GIVEN** o banco recusando a gravação da auditoria nas duas tentativas, e o Provedor tendo respondido
- **WHEN** o Pedido termina
- **THEN** o contador de contingência sobe 1 com o `tenant_id` do Pedido, o log `audit_contingency` é gravado e o cliente recebe a resposta original

#### Scenario: Bloqueado com auditoria indisponível
- **GIVEN** um Pedido bloqueado por orçamento e a gravação da auditoria falhando
- **WHEN** o cliente recebe `503 audit_unavailable`
- **THEN** o contador de contingência não muda

### Requirement: Trace do Pedido
Atende à história 2. Cada Pedido de `/v1/messages` SHALL gerar um span do Pedido, filho do span HTTP, com os atributos `request_id`, `tenant_id`, `team_id`, `user_id`, `frente`, alias pedido, alias resolvido, motivo da Rota, `status` e `error_code` (os que se aplicarem), e spans filhos para a chamada ao Provedor e para o fechamento (Liquidação ou liberação mais a auditoria). Um Pedido que termina em erro SHALL marcar o span do Pedido como erro, com o `error_code`.

#### Scenario: Pedido ok
- **WHEN** um Pedido termina `200`
- **THEN** existe o span do Pedido com os atributos acima, um span do Provedor e um do fechamento, todos no mesmo trace do span HTTP

#### Scenario: Pedido recusado antes do Provedor
- **GIVEN** um Pedido que recebe `403 alias_not_allowed`
- **WHEN** ele termina
- **THEN** o span do Pedido está marcado como erro com `error_code` `alias_not_allowed` e não existe span do Provedor

### Requirement: Nenhum conteúdo nem segredo na telemetria
Atende à história 2. Nenhuma métrica, span (nome ou atributo), evento de span ou log exportado SHALL conter o texto do campo `model` (a menos que seja `orbita-auto` ou um alias do Catálogo), prompt, resposta, valor mascarado, texto de mensagem de erro, token de autenticação nem header `Authorization` ou `x-api-key`. A instrumentação SHALL NOT capturar corpo de requisição ou resposta.

#### Scenario: Pedido com PII e segredo
- **GIVEN** um Pedido com CPF, e-mail e uma chave de API sintéticos no prompt
- **WHEN** ele termina e a telemetria coletada é percorrida
- **THEN** nenhum valor de atributo, rótulo ou mensagem de log contém o CPF, o e-mail, a chave, o texto do prompt, o texto da resposta nem o token do cliente

#### Scenario: Texto livre no campo model
- **GIVEN** um Pedido cujo `model` é um texto livre com CPF e e-mail sintéticos (nem `orbita-auto` nem alias do Catálogo)
- **WHEN** ele termina e a telemetria e os logs coletados são percorridos
- **THEN** o atributo do alias pedido vale `desconhecido`, e nem o span nem o log trazem o texto do campo; com `orbita-auto` ou um alias do Catálogo, o atributo traz o próprio alias

#### Scenario: Pedido com erro do Provedor
- **GIVEN** o Provedor falhando com mensagem de erro própria
- **WHEN** o Pedido termina com `502`
- **THEN** o span registra só o `error_code` canônico, sem a mensagem do Provedor

### Requirement: Exportação OTLP configurável
Atende às histórias 2 e 5. O Gateway SHALL exportar métricas, traces e logs por OTLP para o endereço de `OTEL_EXPORTER_OTLP_ENDPOINT`, identificando-se como `orbita-gateway` (ou o valor de `OTEL_SERVICE_NAME`). Sem a variável, nenhum exportador SHALL ser ativado. Falha ou indisponibilidade do destino SHALL NOT alterar o resultado, o status nem a latência observada pelo cliente de nenhum Pedido.

#### Scenario: Sem destino configurado
- **WHEN** o Gateway sobe sem `OTEL_EXPORTER_OTLP_ENDPOINT`
- **THEN** sobe normalmente, atende Pedidos e não tenta nenhuma conexão de telemetria

#### Scenario: Destino fora do ar
- **GIVEN** `OTEL_EXPORTER_OTLP_ENDPOINT` apontando para um endereço que não responde
- **WHEN** o Gateway atende um Pedido
- **THEN** o cliente recebe a resposta normal e o `/health/ready` continua `200`

### Requirement: Painel do MVA no compose
Atende à história 5. O `docker compose up` SHALL subir um Aspire Dashboard com acesso anônimo, a porta da interface publicada somente em `127.0.0.1`, e o Gateway configurado para enviar a telemetria a ele. O painel SHALL NOT ser pré-requisito do Gateway: o `gateway` não espera por ele e sobe sem ele. A porta de recepção OTLP SHALL NOT ser publicada no host.

#### Scenario: Subida pelo compose
- **WHEN** o avaliador roda `docker compose up`
- **THEN** o painel responde em `http://127.0.0.1:<porta>` sem login, e um Pedido ao Gateway aparece nas métricas e nos traces do painel

#### Scenario: Porta restrita ao loopback
- **WHEN** o `docker compose config` é lido
- **THEN** as portas publicadas do painel têm o prefixo `127.0.0.1` e a porta OTLP não aparece
