# Spec Delta

## MODIFIED Requirements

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
