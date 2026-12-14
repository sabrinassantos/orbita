# dev-cli-access Specification

## Purpose

Define como a CLI `orbita` (Frente Dev) encontra o Gateway, obtém a identidade do Usuário, aparece para o Gateway como a Frente Dev e traduz as recusas do Gateway em mensagem e código de saída. Atende às histórias 4 e 5 da proposta.

## ADDED Requirements

### Requirement: A CLI fala com o Gateway só por HTTP, pelo SDK oficial
Atende à história 5. A CLI SHALL enviar todo pedido de modelo a `/v1/messages` do Gateway pelo SDK oficial da Anthropic, sem streaming, e SHALL NOT chamar nenhum Provedor diretamente nem referenciar `Core`, `Data`, `Api` ou os adaptadores. A URL do Gateway SHALL vir de `ORBITA_GATEWAY_URL` (padrão `http://127.0.0.1:8080`).

#### Scenario: Pedido pelo caminho real
- **WHEN** a CLI faz uma revisão contra o Gateway de teste com o Simulated
- **THEN** o Gateway recebe um `POST /v1/messages` com `stream` ausente ou falso e o Simulated registra uma chamada

#### Scenario: Gateway fora do ar
- **GIVEN** nada escutando na URL configurada
- **WHEN** a CLI roda qualquer comando
- **THEN** ela imprime que não alcançou o Gateway naquela URL e sai com 3

### Requirement: A identidade vem de um Usuário de teste ou de um token informado
Atende à história 5. Sem `ORBITA_TOKEN`, a CLI SHALL pedir um token a `POST /dev/token` para o Usuário escolhido em `--user` (`ana` ou `bruno`; padrão `ana`), com `client_id` `orbita-dev` e o Tenant desse Usuário, e SHALL usá-lo como `Authorization: Bearer`. Com `ORBITA_TOKEN`, a CLI SHALL usá-lo e SHALL NOT chamar `/dev/token`.

#### Scenario: Ana por padrão
- **WHEN** a CLI roda `orbita usage` sem `--user`
- **THEN** o consumo mostrado é o de Ana, do Tenant `vertice`

#### Scenario: Bruno
- **WHEN** a CLI roda `orbita usage --user bruno`
- **THEN** o consumo mostrado é o de Bruno, do Tenant `acme`, com o limite do Plano premium

#### Scenario: Usuário desconhecido
- **WHEN** `--user` traz um nome fora de `ana` e `bruno`
- **THEN** a CLI lista os valores aceitos e sai com 1 sem chamar o Gateway

#### Scenario: Token informado
- **GIVEN** `ORBITA_TOKEN` definido
- **WHEN** a CLI roda `orbita usage`
- **THEN** nenhuma chamada a `/dev/token` é feita e o Gateway recebe o token informado

#### Scenario: Gateway sem /dev/token
- **GIVEN** o Gateway fora de `Development`
- **WHEN** a CLI roda sem `ORBITA_TOKEN`
- **THEN** ela explica que o emissor de teste só existe em desenvolvimento, sugere `ORBITA_TOKEN` e sai com 3

#### Scenario: Resposta inesperada do emissor de teste
- **WHEN** `/dev/token` responde `200` com um corpo que não é JSON, sem `access_token` ou com `access_token` vazio
- **THEN** a CLI informa que o Gateway respondeu em formato inesperado, sai com 3 e não consulta mais nada

#### Scenario: URL do Gateway inválida
- **GIVEN** `ORBITA_GATEWAY_URL` com um valor que não é URL `http` ou `https`
- **WHEN** a CLI roda qualquer comando
- **THEN** ela informa o valor inválido, sai com 3 e não faz nenhuma chamada

### Requirement: Os pedidos da CLI contam como a Frente Dev
Atende à história 5. Todo token obtido pela CLI em `/dev/token` SHALL levar `client_id` `orbita-dev`, para o Gateway registrar a Frente Dev na auditoria e nas métricas.

#### Scenario: Frente na auditoria
- **WHEN** a CLI faz uma revisão como Ana
- **THEN** a linha de auditoria do pedido tem a Frente `Dev` e o Usuário de Ana

### Requirement: Recusas do Gateway viram mensagem legível e código de saída 2
Atende à história 4. Quando o Gateway recusa o pedido com um código canônico, a CLI SHALL imprimir uma mensagem em pt-BR própria desse código, com o `request_id`, e SHALL sair com 2. Um código desconhecido SHALL aparecer com o código e o `request_id`, sem o texto do pedido.

#### Scenario: Códigos cobertos
- **WHEN** o Gateway responde `budget_exceeded`, `rate_limited`, `concurrency_limit_exceeded`, `context_too_large`, `alias_not_allowed`, `user_not_provisioned`, `provider_rate_limited`, `provider_error`, `provider_timeout`, `audit_unavailable` ou `unauthenticated`
- **THEN** a CLI imprime uma mensagem diferente para cada um, com o `request_id`, e sai com 2

#### Scenario: Orçamento esgotado
- **GIVEN** o Teto da equipe de Ana esgotado
- **WHEN** ela roda `orbita review`
- **THEN** a CLI explica que o orçamento da equipe acabou, mostra o `request_id` e sai com 2

#### Scenario: Limite de vazão
- **GIVEN** Ana acima do rate limit
- **WHEN** ela roda `orbita review`
- **THEN** a CLI explica que são muitos pedidos por minuto, informa quanto esperar quando o Gateway enviar `retry-after`, e sai com 2

#### Scenario: Contexto grande demais
- **WHEN** o Gateway responde `400 context_too_large`
- **THEN** a CLI sugere reduzir os arquivos de `--context` ou o diff e sai com 2

#### Scenario: Código desconhecido
- **WHEN** o Gateway responde com um código que a CLI não conhece
- **THEN** a CLI mostra o código e o `request_id` e sai com 2

### Requirement: O conteúdo do diff e dos arquivos nunca vai para log nem para mensagem de erro
Atende à história 4. A CLI SHALL NOT escrever o texto do diff, dos arquivos de contexto ou da revisão em nenhum log nem em mensagem de erro. A revisão SHALL ir só para a saída padrão do comando que a pediu.

#### Scenario: Erro depois de montar o pedido
- **GIVEN** um diff e um arquivo de contexto com marcadores únicos
- **WHEN** o Gateway recusa o pedido
- **THEN** nem a saída de erro nem a saída padrão contêm os marcadores

### Requirement: Sem chave de API na CLI
Atende à história 5. A CLI SHALL NOT ler `ANTHROPIC_API_KEY` nem enviar `x-api-key` com chave de provedor. O Gateway é o único que guarda a chave do Provedor.

#### Scenario: Variável presente no ambiente
- **GIVEN** `ANTHROPIC_API_KEY` definida no ambiente
- **WHEN** a CLI faz um pedido
- **THEN** nenhum cabeçalho do pedido contém o valor da variável
