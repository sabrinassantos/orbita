# Design

## Context

O Gateway já expõe tudo o que o Office precisa: `POST /dev/token` (só em `Development`), `POST /v1/messages` (sem streaming, com Mascaramento e restauração de PII), `GET /v1/usage` e os headers `x-orbita-budget-warning`, `x-orbita-route-*` e `x-orbita-request-id`. A CLI Dev (`proto-dev-cli`) já provou o padrão: Aplicação cliente fina, `orbita-auto`, Usuário de teste, medidor, erros traduzidos. O Office repete esse padrão em uma página estática. `web/office/` existe vazio, o `Program.cs` da `Api` não serve arquivos estáticos e o `Dockerfile.gateway` publica só a `Api` (copiando o repositório inteiro no estágio de build).

## Goals / Non-Goals

**Goals**
- `docker compose up --build` e `http://127.0.0.1:8080/office/` mostram o fluxo completo, com Ana e Bruno, sem chave.
- Mesmo origin (sem CORS), sem recurso externo, sem build, sem framework.
- Nenhum conteúdo da pessoa fica guardado no navegador.

**Non-Goals**
- `.docx`, PDF, `.xlsx`, imagem, streaming, login real, histórico, teste de navegador automatizado.

## Decisions

1. **Estáticos servidos pela `Api`, de uma fonte só.** No `Orbita.Gateway.Api.csproj`, `<Content Include="..\..\web\office\**" Link="office\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />`. No `Program.cs`, `UseStaticFiles` com `PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "office"))` e `RequestPath = "/office"`, e `UseDefaultFiles` para `/office/` abrir o `index.html`. Vantagens: o `Dockerfile.gateway` não muda (o `publish` já leva o `Content`), os testes com `WebApplicationFactory` enxergam a pasta (fica em `bin/.../office`) e não há cópia dupla. Alternativa descartada: `wwwroot/` dentro da `Api` (duplica a fonte, e `web/office/` é o lugar decidido).
2. **Ordem do pipeline.** Os arquivos estáticos entram depois do `RequestIdMiddleware` e antes da autenticação, de modo que a página não exige token e os outros caminhos seguem protegidos. Se a pasta não existir (build sem `web/office`), a `Api` falha cedo com mensagem clara em vez de servir `404` sem explicação (checagem de inicialização, no mesmo padrão de `BudgetStartupCheck`).
3. **Arquivos da página.** `index.html` (estrutura e rótulos), `office.css` (tema simples, foco visível, sem fonte externa), `office-core.js` (regras puras: constantes, validar arquivo, traduzir erro, montar o corpo do pedido, ler os headers de aviso; sem DOM e sem rede) e `office.js` (rede e DOM, importa o `office-core.js`; módulos ES, sem dependência). A separação deixa a lógica pura isolada, pronta para teste com Node na Fase 1, e é a razão dos `export` do núcleo.
4. **Como testar o JS sem framework de navegador.** O projeto de testes é .NET e a imagem `tests` não tem Node. Decisão: **(a)** os testes de integração leem os arquivos publicados e checam as regras estáticas (sem host externo, sem `localStorage` etc., `client_id` `orbita-office`, `orbita-auto`, caminhos relativos); **(b)** um teste de integração reproduz, em C#, **a mesma sequência de chamadas HTTP** da página (token como `orbita-office`, `POST /v1/messages` com CPF, `GET /v1/usage`) e confere Frente `Office` na auditoria, restauração da PII e consumo; **(c)** a lógica do JS é verificada manualmente no navegador (seção "Verificação manual" nas tarefas), com roteiro curto. Limite declarado: regressões só no JS (DOM e validação) não são cobertas por teste automatizado no MVA. Se a imagem de testes ganhar Node mais tarde, `office.js` já está separado para isso (Fase 1).
5. **Identidade.** `POST /dev/token` com `{"sub","tenant_id","client_id":"orbita-office"}` ao abrir e ao trocar de Usuário; token em variável do módulo, nunca em armazenamento. `401` em chamada autenticada (token expirado) pede um token novo e repete **só** o `GET /v1/usage`; o `POST /v1/messages` não é repetido sozinho (sem idempotência no MVA, repetir seria outro gasto): a página pede o token novo e orienta a clicar de novo. `404` no `/dev/token` vira "emissor de desenvolvimento indisponível" (Fase 1: Keycloak).
6. **Pedido.** `POST /v1/messages` com `model: "orbita-auto"`, `max_tokens: 1024`, `system` com a instrução do resumo (pt-BR, fiel ao texto, sem inventar, manter os marcadores como `[CPF_1]` intactos) e `messages: [{role:"user", content: <texto>}]`. O texto vai como string, nunca concatenado em HTML. Limite de 200 000 bytes medido com `TextEncoder` sobre o texto final (colado ou lido).
7. **Leitura do arquivo.** `File.text()` decodifica em UTF-8; presença de `\u0000` ou `�` classifica como binário. Extensão checada pelo nome em minúsculas. Tamanho checado por `file.size` antes de ler.
8. **Renderização.** Resumo e mensagens entram por `textContent`, nunca `innerHTML`. Mensagens de erro e avisos em `role="alert"`/`aria-live="polite"`.
9. **Medidor.** `GET /v1/usage` mostra gasto, reservado, limite e percentual como vêm. Atualiza ao abrir, ao trocar de Usuário e no `finally` de cada resumo. Destaque a partir de 80% (constante da página, o Gateway não expõe o limiar; ver Riscos). O medidor usa texto, não só cor.
10. **Erros.** Tabela `error.code` → mensagem pt-BR no `office.js` (`budget_exceeded`, `rate_limited`, `context_too_large`, `alias_not_allowed`, `user_not_provisioned`, `unauthenticated`, `provider_*`, `audit_unavailable`, `invalid_request`, `unsupported_content`, padrão), sempre com o `request_id` do corpo ou do header. O corpo bruto nunca aparece.
11. **Sem estado e sem conteúdo no Gateway.** Nada muda no Gateway além de servir arquivos: o teste de arquitetura de "sem campo estático mutável" continua valendo (o `Program.cs` não declara estado).

## Risks / Trade-offs

- **Sem teste automatizado de DOM.** Mitigado por funções puras separadas, testes de contrato do fluxo em C# e roteiro manual; declarado nos docs.
- **Limiar de 80% duplicado na página.** Se o Gateway mudar o padrão, o destaque diverge. O aviso real (`x-orbita-budget-warning`) é sempre mostrado quando vem. Fase 1: expor o limiar em `GET /v1/usage`.
- **Página sem autenticação e sem CSP.** Sem segredo na página e sem recurso externo (testado); cabeçalhos de segurança ficam para a Fase 1.
- **`/dev/token` aceita qualquer `client_id`** (limite já declarado): a página pode se passar por qualquer Frente; com Keycloak isso deixa de valer.
- **Texto com PII no navegador e no corpo do pedido.** Esperado: o Mascaramento é do Gateway. A página não persiste nada.
- **Arquivos estáticos e `bin/`:** se alguém rodar a `Api` fora do build padrão, a pasta `office` pode não existir; a checagem de inicialização trata.

## Open Questions

- Nenhuma que bloqueie. Se sobrar tempo: botão de copiar o resumo (não entra nos requisitos).
