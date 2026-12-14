# request-routing Specification

## Purpose

Define a **Rota** do Gateway: como um pedido com o alias `orbita-auto` é encaminhado ao `orbita-economico` ou ao `orbita-premium` por uma regra determinística, como o Plano limita essa escolha, como o tamanho do prompt é estimado e quando o pedido é recusado por `context_too_large`. Atende às histórias 1 a 5 da proposta.

## Requirements

### Requirement: O alias orbita-auto aciona a rota automática
Atende às histórias 1 e 3. O Gateway SHALL tratar `orbita-auto` como alias reservado do núcleo, fora do Catálogo, aceito para todo Usuário autenticado e provisionado sem depender do Plano, e SHALL resolvê-lo para um alias real do Catálogo antes de validar o Plano e chamar o Provedor. Qualquer outro alias válido SHALL ser usado como pedido, com motivo de Rota `alias_explicito`.

#### Scenario: Pedido curto vai para o econômico
- **GIVEN** Bruno, com Plano premium
- **WHEN** ele envia `model: orbita-auto` com uma mensagem curta e sem `tools`
- **THEN** a resposta é `200`, o Simulated recebe `simulated-economico`, `x-orbita-route-alias` é `orbita-economico` e `x-orbita-route-reason` é `padrao`

#### Scenario: Alias explícito é respeitado
- **GIVEN** Bruno, com Plano premium
- **WHEN** ele envia `model: orbita-premium` com uma mensagem curta
- **THEN** o Provedor recebe o modelo do premium e `x-orbita-route-reason` é `alias_explicito`

#### Scenario: Alias desconhecido continua recusado
- **WHEN** o pedido traz `model: orbita-automatico`
- **THEN** a resposta é `400` com `error.code: unknown_model` e o Simulated registra zero chamadas

### Requirement: A regra da Rota é determinística e usa só o pedido
Atende à história 1. Para `orbita-auto`, o Gateway SHALL escolher `orbita-premium` se o pedido trouxer `tools` (motivo `uso_de_tools`) ou se o prompt estimado passar de 2.000 tokens (motivo `prompt_longo`); caso contrário, `orbita-economico` (motivo `padrao`). Havendo os dois sinais, o motivo é `uso_de_tools`. A regra SHALL ignorar Usuário, Tenant, Frente, hora e qualquer chamada a outro modelo; o limite e os aliases de destino SHALL vir de configuração.

#### Scenario: Prompt longo
- **GIVEN** Bruno e um prompt de 6.001 caracteres (2.001 tokens estimados)
- **WHEN** ele envia `model: orbita-auto`
- **THEN** a Rota é `orbita-premium` com motivo `prompt_longo`

#### Scenario: Limite exato não promove
- **GIVEN** um prompt de 6.000 caracteres (exatamente 2.000 tokens estimados)
- **WHEN** Bruno envia `model: orbita-auto`
- **THEN** a Rota é `orbita-economico` com motivo `padrao`

#### Scenario: Presença de tools
- **WHEN** Bruno envia `model: orbita-auto` com `tools` e mensagem curta
- **THEN** a Rota é `orbita-premium` com motivo `uso_de_tools`

#### Scenario: Tools e prompt longo juntos
- **WHEN** Bruno envia `orbita-auto` com `tools` e prompt acima de 2.000 tokens
- **THEN** o motivo é `uso_de_tools`

#### Scenario: Mesma entrada, mesma Rota
- **WHEN** o mesmo pedido é enviado duas vezes por Usuários de Tenants diferentes com acesso ao premium
- **THEN** o alias e o motivo da Rota são idênticos nas duas respostas

### Requirement: Premium negado pelo Plano cai no econômico com aviso
Atende à história 2. Se a Rota automática escolher o premium e o Plano do Usuário não permitir, o Gateway SHALL usar `orbita-economico`, devolver o header `x-orbita-route-warning` e registrar o motivo `premium_negado_por_plano`. Só o pedido com `orbita-premium` explícito fora do Plano SHALL receber `403 alias_not_allowed`.

#### Scenario: Plano básico com pedido complexo
- **GIVEN** Ana, com Plano básico
- **WHEN** ela envia `model: orbita-auto` com `tools`
- **THEN** a resposta é `200`, `x-orbita-route-alias` é `orbita-economico`, `x-orbita-route-reason` é `premium_negado_por_plano` e `x-orbita-route-warning` está presente

#### Scenario: Premium explícito no Plano básico
- **GIVEN** Ana, com Plano básico
- **WHEN** ela envia `model: orbita-premium`
- **THEN** a resposta é `403` com `error.code: alias_not_allowed` e o Simulated registra zero chamadas

#### Scenario: Plano alterado vale no pedido seguinte
- **GIVEN** Ana com Plano básico, que recebe `premium_negado_por_plano` num pedido com `tools`
- **WHEN** o Plano dela passa a incluir `orbita-premium` no banco e ela repete o pedido, sem novo token
- **THEN** a Rota é `orbita-premium` com motivo `uso_de_tools`

### Requirement: Um estimador de tokens único no núcleo
Atende à história 5. O núcleo SHALL estimar os tokens de entrada como o total de caracteres do texto **já mascarado** das mensagens (incluindo `system`) dividido por 3 e arredondado para cima, com o divisor em configuração, e SHALL usar essa mesma função para a Rota e para o `MaxInputTokens`. A estimativa SHALL ser determinística e não chamar nenhum Provedor.

#### Scenario: Conta do estimador
- **WHEN** o texto das mensagens tem 3.000, 3.001 e 0 caracteres
- **THEN** a estimativa é 1.000, 1.001 e 0 tokens

#### Scenario: Divisor configurável
- **WHEN** o divisor da configuração é 4 e o texto tem 4.001 caracteres
- **THEN** a estimativa é 1.001 tokens

#### Scenario: Mensagem system conta
- **WHEN** o pedido traz `system` de 3.000 caracteres e uma mensagem de 3.000 caracteres
- **THEN** a estimativa é 2.000 tokens

#### Scenario: Texto mascarado
- **WHEN** o pedido traz um texto de 2.991 caracteres mais um e-mail de 30 caracteres, que o Mascaramento troca por `[EMAIL_1]` (9 caracteres)
- **THEN** a estimativa é de 1.000 tokens (3.000 caracteres), e não de 1.007

### Requirement: Prompt acima do MaxInputTokens é recusado cedo
Atende à história 4. Se o prompt estimado passar do `MaxInputTokens` do alias final da Rota, o Gateway SHALL devolver `400 context_too_large` antes de qualquer Reserva de orçamento e sem chamar o Provedor. A verificação SHALL valer para alias explícito e para `orbita-auto`.

#### Scenario: Alias explícito acima do limite
- **GIVEN** o catálogo de teste com `MaxInputTokens` de 1.000 para `orbita-economico`
- **WHEN** Ana envia `model: orbita-economico` com 3.001 caracteres
- **THEN** a resposta é `400` com `error.code: context_too_large` e o Simulated registra zero chamadas

#### Scenario: Rota automática acima do limite do alias final
- **GIVEN** `MaxInputTokens` de 2.000 em `orbita-economico` e 10.000 em `orbita-premium` no catálogo de teste, e Ana com Plano básico
- **WHEN** Ana envia `model: orbita-auto` com 9.000 caracteres (3.000 tokens estimados) e `tools`
- **THEN** a Rota cai no econômico por `premium_negado_por_plano` e a resposta é `400 context_too_large`, porque o limite que vale é o do econômico, e não o do premium

#### Scenario: No limite exato
- **WHEN** o prompt estimado é igual ao `MaxInputTokens`
- **THEN** o pedido segue para o Provedor

### Requirement: A Rota fica visível e registrada sem conteúdo
Atende às histórias 1 e 3. O Gateway SHALL devolver `x-orbita-route-alias` e `x-orbita-route-reason` em toda resposta `200`, SHALL gravar o alias escolhido, o Provedor, o modelo no Provedor e o motivo na linha de auditoria do Pedido (capacidade `audit-trail`), e SHALL registrar no log estruturado só esses metadados, nunca o conteúdo do prompt ou da resposta.

#### Scenario: Headers e log
- **WHEN** Bruno envia um pedido `orbita-auto` com texto reconhecível
- **THEN** a resposta traz os dois headers e o log do pedido contém `route_alias` e `route_reason`, mas nenhum trecho do texto enviado

#### Scenario: Pedido recusado antes da Rota
- **WHEN** o pedido é recusado por `streaming_not_supported`, `invalid_request` ou `unknown_model`
- **THEN** a resposta não traz `x-orbita-route-alias` e a linha de auditoria tem alias, Provedor e motivo da Rota nulos

#### Scenario: Rota na linha de auditoria
- **WHEN** Bruno envia um pedido `orbita-auto` com `tools`
- **THEN** a linha de auditoria traz o alias final e o motivo `uso_de_tools`, os mesmos dos headers

### Requirement: A Rota não cria estado nem isola mal os Tenants
Atende às histórias 1 e 2. O Gateway SHALL decidir a Rota só com dados do pedido e do Plano lido do banco no mesmo pedido, sem cache ou contador em memória entre pedidos, e a Rota SHALL ser a mesma para Usuários de Tenants diferentes com o mesmo Plano e o mesmo pedido.

#### Scenario: Isolamento entre Tenants
- **GIVEN** Ana (`vertice`, Plano básico) e Bruno (`acme`, Plano premium)
- **WHEN** cada um envia o mesmo pedido `orbita-auto` com `tools`
- **THEN** Ana recebe `premium_negado_por_plano` e Bruno recebe `uso_de_tools`, e nenhuma resposta contém dado do Plano ou do Tenant do outro

#### Scenario: Duas instâncias
- **WHEN** o mesmo pedido é atendido por duas instâncias do Gateway no mesmo banco
- **THEN** a Rota e o motivo são os mesmos
