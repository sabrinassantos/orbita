# Proposal

## Why

O Gateway fala "o formato da Anthropic" para que o SDK oficial, a CLI Dev e, na Fase 1, o Claude Code funcionem só trocando a URL base. Até aqui essa promessa é verificada por testes que montam o JSON à mão (`PostAsJsonAsync`), ou seja, **por quem escreveu o Gateway e conhece o que ele devolve**. Nada prova que o cliente real aceita a resposta: um campo faltando em `/v1/models`, um `stop_reason` fora do enum ou um erro em formato diferente só apareceria na change `proto-dev-cli`, tarde e sem rede de segurança. Esta change (4b de 8) fecha a lacuna com um **teste de contrato**: o SDK oficial da Anthropic para C# (o mesmo pacote `Anthropic` que o adaptador já usa) apontado para o Gateway, contra o Simulated e sem chave.

## What Changes

- **Projeto de testes:** `Orbita.Gateway.IntegrationTests` passa a referenciar o pacote `Anthropic` (a mesma versão do adaptador) e ganha uma classe de testes de contrato. O teste usa o `GatewayFactory` (Gateway real, Postgres, Simulated), cria o `AnthropicClient` com o `HttpClient` do `TestServer` e `BaseUrl` local, e fala com o Gateway **só pelo SDK**: nada de JSON montado à mão nesses testes.
- **Cenários cobertos (sem streaming):**
  - `Messages.Create` em `/v1/messages`: o SDK desserializa a resposta (`Id`, `Model`, `Role`, `Content` de texto, `StopReason`, `Usage`), e o texto devolvido bate com o do Simulated.
  - `Models.List` em `/v1/models`: lista só os aliases do Plano do Usuário (Ana sem `orbita-premium`, Bruno com).
  - Autenticação pelos dois caminhos: `ApiKey` do SDK (header `x-api-key`) e `AuthToken` (`Authorization: Bearer`).
  - Erros: `stream: true`, alias desconhecido, alias fora do Plano e orçamento esgotado chegam ao SDK como exceção tipada (`AnthropicBadRequestException`, `AnthropicForbiddenException`, `AnthropicRateLimitException`), com o `error.code` estável legível no corpo do erro e o `request_id` presente.
  - `Messages.CreateStreaming` recebe `400 streaming_not_supported` como exceção legível, não como falha de parse.
  - Sem retry escondido: o SDK repete `429` e `5xx` por padrão; o teste mede que um `400` não é repetido e que o pedido com `x-stainless-retry-count` aparece na contagem do Simulated só uma vez quando o cliente é configurado sem retry.
- **Correções no Gateway, se o SDK rejeitar algo.** O teste é o instrumento de descoberta: se o SDK não desserializar um campo, a divergência é um **erro do Gateway** a corrigir no formato (e na spec `gateway-messages`/`model-catalog`), nunca um desvio no teste. Esta proposta não adivinha quais correções serão necessárias; a tarefa 1.1 as lista antes de qualquer mudança.
- **Compose:** nenhuma mudança. O serviço `tests` já roda `dotnet test Orbita.sln` contra o Simulated sem chave; os novos testes entram no mesmo comando.
- **Fora do teste automatizado:** um teste manual opcional com a chave real da Anthropic continua sendo a do `gateway-budget` (já arquivado); esta change não o altera.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Testes e evals": o **teste de contrato** com o SDK oficial da Anthropic para C#, em `/v1/messages` e `/v1/models` sem streaming, mais `stream: true` recebendo `400 streaming_not_supported` legível pelo SDK; roda no serviço `tests`, contra o Simulated, sem chave.
- "Autenticação": o token por `Authorization: Bearer` e por `x-api-key`, "para o SDK oficial da Anthropic e o Claude Code funcionarem sem adaptação".
- "Frente pelo `azp`": o `azp` fora da tabela (o SDK chamando direto) é aceito com `frente = null`; "recusar quebraria o teste de contrato com o SDK". O teste confere isso.
- "Limite do MVA (streaming)": Claude Code, Codex e Cursor recebem `400 streaming_not_supported`; o teste fixa o que o SDK vê nesse caso.

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| O teste de contrato fica em `Orbita.Gateway.IntegrationTests`, sem projeto novo | Ele usa `GatewayFactory` e Postgres, que é a definição de integração do `AGENTS.md`. Um projeto só para ele repetiria `TestDb` e a fábrica. |
| O SDK é apontado para o Gateway com o `HttpClient` do `TestServer`, não por uma porta de rede | É o mesmo caminho do SDK (serialização, headers, desserialização, tratamento de erro), sem porta fixa nem Docker extra. O que o teste não cobre é TLS e HTTP/2, que não são do contrato de formato. |
| Divergência entre o SDK e o Gateway se corrige no Gateway, com a spec | A promessa do produto é compatibilidade com o formato da Anthropic; o teste existe para proteger essa promessa, não para se adaptar ao que o Gateway já faz. |
| Versão do pacote `Anthropic` fixa e igual à do adaptador (`13.20.0`) | Uma subida de versão do SDK é uma mudança consciente, com o teste de contrato como rede de segurança. |

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Streaming de verdade (`Messages.CreateStreaming` com eventos SSE) | Fora do MVA; primeira entrega da Fase 1. Aqui só o `400` recusado, legível. |
| Claude Code, Codex e Cursor reais | Dependem de streaming e de tool use (Fase 1); e não são automatizáveis no CI. |
| Imagens, documentos, `tool_use` e `tools` no formato do SDK | O Gateway recusa bloco que não é texto com `400 unsupported_content`; o teste confere essa recusa pelo SDK, mas não implementa o suporte. |
| Outros SDKs (Python, TypeScript, Java) | Um SDK basta para provar o contrato de formato; o formato é o mesmo. O mais barato de manter é o do .NET, que já está no repositório. |
| Teste de contrato contra o provedor real da Anthropic | É o teste manual do `gateway-budget` e os evals (`quality-evals`); aqui o contrato é o do **Gateway**, não o do provedor. |
| Métrica de retries (`x-stainless-retry-count`) | Change `gateway-observability`. Aqui só se confere que o Gateway aceita o header. |

## Histórias de usuário

1. **Como desenvolvedor, quero apontar o SDK oficial da Anthropic para o Gateway e receber uma mensagem que o SDK desserializa sem ajuste, para integrar a CLI Dev e meus scripts trocando só a URL base e a chave.**
   - `Messages.Create` com um alias permitido devolve `Message` completo (`Id`, `Role`, `Content`, `StopReason`, `Usage`) e o texto do Simulated.
   - O token funciona em `ApiKey` (`x-api-key`) e em `AuthToken` (`Authorization: Bearer`).
   - O SDK com `azp` fora da tabela de Frentes é aceito (sem Frente).
2. **Como membro, quero que o SDK liste só os modelos que meu Plano permite, para o seletor de modelos do cliente nunca oferecer uma opção que o Gateway vai recusar.**
   - `Models.List` de Ana traz `orbita-auto` e `orbita-economico`; o de Bruno também traz `orbita-premium`.
3. **Como desenvolvedor, quero que todo erro do Gateway chegue ao SDK como exceção tipada com o código estável, para tratar `budget_exceeded` e `alias_not_allowed` no meu código sem ler texto.**
   - `400`, `403` e `429` viram a exceção correspondente do SDK, com `error.code` e `request_id` legíveis no corpo.
   - `stream: true` (inclusive via `CreateStreaming`) vira `400 streaming_not_supported` legível, não uma falha de parse.
   - Um `400` não é repetido pelo SDK; o Gateway aceita o header `x-stainless-retry-count`.
4. **Como operação da Órbita, quero um teste que falhe quando o formato do Gateway deixar de ser aceito pelo SDK oficial, para não descobrir a incompatibilidade no demo.**
   - O teste usa só o SDK (nenhum JSON à mão), roda no serviço `tests` do compose, contra o Simulated, sem chave.
   - Os cenários rodam sob o isolamento já existente: um Usuário de um Tenant nunca vê alias, uso nem dado de outro.

## Capabilities

### New Capabilities
- `sdk-contract`: o contrato de compatibilidade do Gateway com o SDK oficial da Anthropic: o que o SDK precisa ver em `/v1/messages`, `/v1/models` e nos erros, como o teste de contrato é montado e o que o define como falha.

### Modified Capabilities
- Nenhuma de início. Se o teste revelar divergência de formato, o delta correspondente em `gateway-messages` ou `model-catalog` entra por `/openspec-update-change` antes da correção, e esta lista é atualizada.

## Impact

- **Código:** nenhum no caso ideal; correções pontuais em `Orbita.Gateway.Api/Anthropic` (`AnthropicMapper`, `AnthropicErrorWriter`, `AnthropicEndpoints`) se o SDK rejeitar algo.
- **Testes:** `tests/Orbita.Gateway.IntegrationTests` ganha a referência ao pacote `Anthropic` `13.20.0` e a classe `SdkContractTests`. O teste de arquitetura continua verde (o `Core` não referencia o pacote; o pacote só entra no projeto de testes e no adaptador).
- **Compose e CI:** sem mudança; `docker compose --profile tests run --rm --build tests` roda o novo teste.
- **Configuração e banco:** nenhuma. Usa o seed existente (Ana e Bruno).
- **Documentação:** `docs/decisoes-mva.md` (decisões novas acima) e `AI-LOG.md` ao fim (inclusive o que o SDK revelou).
- **Fixtures:** só tokens do `TestIssuer` e o seed; nenhum dado pessoal.
- **Pontos em aberto:** quais exceções tipadas o SDK 13.20.0 expõe e como o corpo do erro fica acessível (nomes exatos); a tarefa 1.1 confirma lendo o pacote antes de escrever os testes.
