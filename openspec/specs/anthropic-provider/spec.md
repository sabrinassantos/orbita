# anthropic-provider Specification

## Purpose

Define o adaptador da Anthropic como Provedor real do Gateway: como ele é registrado, de onde vem a credencial, como seus erros viram erros canônicos e o que acontece sem chave. Atende à história 6 da proposta.

## Requirements

### Requirement: O adaptador é um IChatClient registrado por chave
Atende à história 6. O projeto `Orbita.Providers.Anthropic` SHALL expor o Provedor `anthropic` como `IChatClient`, registrado por chave, resolvido pelo Catálogo. O `Orbita.Gateway.Core` SHALL NOT referenciar o pacote da Anthropic nem o projeto do adaptador (teste de arquitetura).

#### Scenario: Alias apontando para a Anthropic
- **GIVEN** `orbita-economico` com `Provider: anthropic` e a chave configurada
- **WHEN** um pedido chega
- **THEN** o pipeline chama o adaptador Anthropic e nenhum código do `Core` muda

#### Scenario: Teste de arquitetura
- **WHEN** o teste de arquitetura roda
- **THEN** ele falha se o `Core` referenciar o pacote ou o projeto do adaptador Anthropic

### Requirement: A credencial vem do ambiente e nunca é registrada
Atende à história 6. A chave SHALL vir de variável de ambiente ou `dotnet user-secrets`, nunca de arquivo versionado. O Gateway SHALL NOT escrever a chave em log, resposta de erro ou documento, e `.env.example` SHALL trazer só o nome da variável, sem valor.

#### Scenario: Chave em erro
- **GIVEN** uma chave inválida e o Provedor devolvendo `401`
- **WHEN** um pedido é enviado
- **THEN** a resposta é `502 provider_error` e nem a resposta nem os logs contêm a chave

#### Scenario: Repositório sem segredo
- **WHEN** se inspeciona `appsettings*.json` e `.env.example`
- **THEN** não há valor de chave em nenhum

### Requirement: Sem chave o Gateway opera no Simulated
Atende à história 6. Sem a chave configurada, o adaptador Anthropic SHALL NOT ser registrado, e o Gateway SHALL iniciar normalmente com o Catálogo padrão (Simulated). Se o Catálogo apontar um alias para `anthropic` sem chave, a inicialização SHALL falhar citando o alias e o Provedor.

#### Scenario: Padrão do repositório
- **GIVEN** nenhuma chave e o `appsettings.json` do repositório
- **WHEN** o Gateway inicia
- **THEN** ele sobe e os pedidos usam o Simulated

#### Scenario: Alias Anthropic sem chave
- **GIVEN** um alias com `Provider: anthropic` e nenhuma chave
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha com mensagem que cita o alias e o Provedor, sem citar nenhum valor secreto

### Requirement: Erros da Anthropic viram erros canônicos
Atende às histórias 3 e 6. O adaptador SHALL converter timeout, falha de conexão, `429` e 5xx da Anthropic para erros no vocabulário canônico (carregando `retry-after` do `429`), e os demais erros do Provedor (incluindo `401`) para `provider_error`. O cliente SHALL NOT ver o formato de erro da Anthropic.

#### Scenario: 429 da Anthropic
- **GIVEN** a API devolvendo `429` com `retry-after: 3`
- **WHEN** o adaptador é chamado
- **THEN** ele lança o erro canônico de limite do Provedor com espera de 3 s

#### Scenario: retry-after em outros formatos
- **GIVEN** a API devolvendo `429` com `retry-after-ms: 1500`, ou com `retry-after` em data HTTP
- **WHEN** o adaptador é chamado
- **THEN** a espera do erro canônico é arredondada para cima, em segundos (2 s no primeiro caso)

#### Scenario: Tempo esgotado no SDK
- **GIVEN** a chamada HTTP estourando o próprio tempo (cancelamento por timeout sem o cliente ter cancelado)
- **WHEN** o adaptador é chamado
- **THEN** ele lança o erro canônico `provider_timeout`, que a resiliência não repete

#### Scenario: Cancelamento embrulhado pelo SDK
- **GIVEN** o token do chamador cancelado e o SDK devolvendo outra exceção no lugar do cancelamento
- **WHEN** o adaptador é chamado
- **THEN** ele propaga o cancelamento, nunca um `provider_error` repetível

#### Scenario: 529 sobrecarregado
- **GIVEN** a API devolvendo 5xx
- **WHEN** o adaptador é chamado
- **THEN** ele lança o erro canônico de falha transitória do Provedor

#### Scenario: Teste sem rede e sem chave
- **WHEN** a suíte do adaptador roda no CI
- **THEN** ela usa um servidor HTTP falso no lugar da API real e passa sem chave

### Requirement: O custo e o uso seguem o núcleo
Atende à história 6. O adaptador SHALL devolver o uso de tokens no vocabulário do `IChatClient` e SHALL NOT calcular custo. `tools` SHALL NOT ser encaminhado ao Provedor nesta change; quem garante isso é o passo de chamada do núcleo (`ProviderCallStep`), que remove `tools` e o modo de ferramenta das opções antes de chamar qualquer adaptador, e não o adaptador da Anthropic.

#### Scenario: Uso devolvido
- **WHEN** a API devolve a contagem de tokens de entrada e saída
- **THEN** a resposta do adaptador traz `InputTokenCount` e `OutputTokenCount` e nenhum campo de custo

#### Scenario: Pedido com tools
- **WHEN** o pedido traz `tools`
- **THEN** a chamada ao Provedor não inclui `tools` (coberto por teste do `ProviderCallStep`, com um cliente que registra as opções recebidas)
