# Tasks

## 1. Como avaliador, quero abrir a página do Office servida pelo Gateway
- [x] 1.1 No `Orbita.Gateway.Api.csproj`, incluir `web/office/**` como `Content` com `Link` para `office\...` e cópia na saída de build e de publicação
- [x] 1.2 No `Program.cs`, `UseDefaultFiles` e `UseStaticFiles` com `PhysicalFileProvider` sobre `<BaseDirectory>/office`, `RequestPath` `/office`, depois do `RequestIdMiddleware` e antes da autenticação
- [x] 1.3 Checagem de inicialização: falha cedo e com mensagem clara se a pasta `office` não existir na saída
- [x] 1.4 Testes de integração: `/office/` `200 text/html`, `office.js` e `office.css` com o tipo certo, `404` para arquivo inexistente, `/v1/usage` sem token continua `401`
- [x] 1.5 Teste que lê os três arquivos de `web/office/` e falha se algum referencia host externo (`http://`, `https://`, `//`)

## 2. Como pessoa do Office, quero resumir um texto colado ou anexado
- [x] 2.1 `index.html`: seletor de Usuário, caixa de texto, anexo (`.txt,.md,.csv`), botão de resumir, áreas de resumo, aviso, erro e medidor, com rótulos e `aria-live`
- [x] 2.2 `office.css`: tema simples, foco visível, sem fonte nem imagem externa
- [x] 2.3 `office-core.js`, funções puras: validar arquivo (extensão, 200 000 bytes, binário), montar o corpo do pedido (`orbita-auto`, `max_tokens`, `system`, sem streaming), ler headers de aviso e de rota, traduzir `error.code` em pt-BR com `request_id`
- [x] 2.4 `office.js`, rede e DOM: ler arquivo, enviar, mostrar resumo por `textContent`, desabilitar o botão durante o pedido, manter o texto da pessoa em erro
- [x] 2.5 Teste de integração que reproduz a sequência da página (token `orbita-office`, `POST /v1/messages` com CPF sintético e e-mail de `example.com`, Simulated): `200`, PII restaurada na resposta, o Simulated não recebeu o CPF, auditoria com Frente `Office`
- [x] 2.6 Teste que lê `office.js` e `office-core.js` e confere: `client_id` `orbita-office`, alias `orbita-auto`, sem `localStorage`, `sessionStorage`, `document.cookie`, `indexedDB`, `innerHTML` nem `console.`

## 3. Como pessoa do Office, quero ver minha Cota e o Teto da equipe
- [x] 3.1 Tabela mínima de Usuários de teste (Ana e Bruno, `sub` e `tenant_id` do seed) e token novo ao trocar; limpar resumo e aviso na troca
- [x] 3.2 Medidor lendo `GET /v1/usage` ao abrir, ao trocar de Usuário e depois de cada resumo (inclusive recusa); "consumo indisponível" se falhar
- [x] 3.3 Destaque a partir de 80% com texto além da cor
- [x] 3.4 Teste de integração do fluxo: Ana resume e `GET /v1/usage` mostra o gasto; Bruno não vê o consumo de Ana e tem a Cota do Plano premium

## 4. Como pessoa do Office, quero mensagens claras quando o pedido é recusado
- [x] 4.1 Tabela de mensagens por `error.code` e tratamento de `retry-after`, de falha de rede e de `404` no `/dev/token`
- [x] 4.2 Avisos `x-orbita-budget-warning` e `x-orbita-route-warning` em pt-BR, com o alias que atendeu e o `request_id`
- [x] 4.3 Teste de integração com o Gateway real: recusa por orçamento e por `context_too_large` devolvem os códigos que a tabela da página cobre (confere `office.js` contra a lista de códigos)

## 5. Como avaliador do desafio, quero rodar a demonstração só com Docker e sem chave
- [x] 5.1 `docker compose up --build` e abrir `http://127.0.0.1:8080/office/`; sem mudança no `Dockerfile.gateway` nem no compose (se mudar, registrar o motivo)
- [ ] 5.2 Verificação manual no navegador, registrada no `AI-LOG.md`: Ana e Bruno resumem; CPF restaurado; anexo de 250 KB recusado; `.pdf` recusado; medidor atualiza; recusa por orçamento com mensagem legível; recarregar limpa tudo
- [x] 5.3 `README.md`: a demonstração da Frente Office; `AGENTS.md` (Comandos): a URL da página

## 6. Fechamento da change
- [x] 6.1 `docs/decisoes-mva.md`: registrar as decisões novas da proposta e o limite do teste do JS
- [x] 6.2 `docs/arquitetura/arquitetura.md` e `docs/flows/README.md`: Office servido pelo Gateway em `/office/`, limites declarados
- [x] 6.3 Todos os testes passando (`docker compose --profile tests run --rm --build tests`) e `dotnet build Orbita.sln` sem avisos novos
- [x] 6.4 `AI-LOG.md`: o que foi pedido, o que a IA gerou, o que foi corrigido (inclusive erros da IA)

## Workflow follow-up
- [ ] Se o código revelar erro na spec, corrigir com `/openspec-update-change` antes de seguir; ao fim, `/openspec-archive-change`
