# Órbita

Plataforma de IA com três Frentes (Gateway, Office e Dev). Este repositório é a resposta ao desafio Tech Lead DBuilder: o **Gateway** é a camada única de acesso aos modelos, com isolamento entre Tenants, rota entre dois modelos, orçamento por equipe, auditoria imutável e mascaramento de CPF e e-mail.

## Estado do MVA

| Parte | Situação |
|---|---|
| Gateway (`src/`) | Funcional: `/v1/messages`, `/v1/models`, `/v1/usage`, rota, orçamento, auditoria, Mascaramento, observabilidade |
| Testes (`tests/`) | Unitários, de integração, de contrato (SDK da Anthropic) e de arquitetura |
| Evals (`evals/`) | Runner e 6 casos com juiz LLM, sob demanda e com chave real (`docker compose --profile evals run --rm --build evals`); relatório em `docs/resultados/` |
| Protótipo Office (`web/office/`) | Ainda não implementado (fluxo desenhado em `docs/flows/`) |
| Protótipo Dev (`agents/`) | Ainda não implementado (fluxo desenhado em `docs/flows/`) |
| Arquitetura e roadmap | Em `docs/` |

Sem streaming no MVA: `stream: true` recebe `400 streaming_not_supported`.

## Pré-requisitos

- Docker com Docker Compose v2. É só o que o Gateway e os testes precisam.
- `curl` (Linux, macOS ou Git Bash) **ou** PowerShell, para chamar a API.

Não precisa de chave da Anthropic: sem chave, o Gateway usa o adaptador **Simulated**, que responde de forma determinística.

## Rodar em desenvolvimento, no modo simulado

Os comandos abaixo foram executados contra uma instalação limpa. Rode todos na raiz do repositório.

### 1. Conferir que nenhum `.env` liga a Anthropic

O `.env` é **opcional**. Sem ele, o Compose usa senhas de desenvolvimento e o Simulated.

```bash
# Se você NÃO tem .env, não faça nada.
# Se você tem, confira que ele não liga a Anthropic:
grep -E "ANTHROPIC_API_KEY=.+|_PROVIDER=anthropic" .env
```

Se o comando acima mostrar alguma linha, o Gateway chamará a API real (e cobrará). Para o modo simulado, apague ou comente essas linhas (`ANTHROPIC_API_KEY` e todas as `ORBITA_*_PROVIDER`), ou renomeie o arquivo. Para criar um `.env` novo com senhas próprias: `cp .env.example .env` e preencha só as três senhas.

### 2. Subir tudo

```bash
docker compose up --build
```

Isso sobe, nesta ordem: Postgres, `migrate` (Flyway: migrations e seed de desenvolvimento), Gateway e o painel Aspire Dashboard. Na primeira vez, o build leva alguns minutos. Para rodar em segundo plano, use `docker compose up --build -d`.

| Serviço | Endereço |
|---|---|
| Gateway | http://127.0.0.1:8080 |
| Painel de observabilidade (Aspire) | http://127.0.0.1:18888 |
| Postgres (para ferramentas locais) | 127.0.0.1:5433 |

### 3. Esperar o Gateway ficar pronto

```bash
curl http://127.0.0.1:8080/health/ready
```

Deve devolver `200`. Se ainda não, espere alguns segundos e repita.

### 4. Obter um token de teste (só em Development)

O seed cria dois Tenants e dois usuários:

| Usuário | `sub` | Tenant | Plano |
|---|---|---|---|
| Ana | `a0000000-0000-4000-8000-000000000001` | `vertice` | básico |
| Bruno | `b0000000-0000-4000-8000-000000000002` | `acme` | premium |

O `client_id` identifica a Frente: `orbita-office` ou `orbita-dev`.

**Bash**

```bash
TOKEN=$(curl -s -X POST http://127.0.0.1:8080/dev/token \
  -H "Content-Type: application/json" \
  -d '{"sub":"a0000000-0000-4000-8000-000000000001","tenant_id":"vertice","client_id":"orbita-office"}' \
  | sed -E 's/.*"access_token":"([^"]+)".*/\1/')
```

**PowerShell**

```powershell
$token = (Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8080/dev/token `
  -ContentType 'application/json' `
  -Body '{"sub":"a0000000-0000-4000-8000-000000000001","tenant_id":"vertice","client_id":"orbita-office"}').access_token
$h = @{ Authorization = "Bearer $token" }
```

### 5. Listar os modelos permitidos para o usuário

```bash
curl -s http://127.0.0.1:8080/v1/models -H "Authorization: Bearer $TOKEN"
```

```powershell
Invoke-RestMethod -Uri http://127.0.0.1:8080/v1/models -Headers $h
```

A Ana (Plano básico) vê `orbita-auto` e `orbita-economico`. O Bruno (Plano premium) vê também `orbita-premium`.

### 6. Enviar uma mensagem com dados pessoais

O CPF e o e-mail são mascarados antes de chegar ao modelo e restaurados na resposta. Os dados abaixo são sintéticos.

```bash
cat > body.json <<'EOF'
{"model":"orbita-auto","max_tokens":200,"messages":[{"role":"user","content":"Resuma: Ana (ana@example.com, CPF 529.982.247-25) pediu revisao."}]}
EOF
curl -s -i http://127.0.0.1:8080/v1/messages \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  --data-binary @body.json
```

```powershell
$body = '{"model":"orbita-auto","max_tokens":200,"messages":[{"role":"user","content":"Resuma: Ana (ana@example.com, CPF 529.982.247-25) pediu revisão."}]}'
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8080/v1/messages -Headers $h `
  -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
```

No Windows, use `--data-binary @arquivo` (ou o PowerShell com bytes UTF-8). Com `-d '...'` e acentos no Git Bash, o corpo pode sair em outra codificação e o Gateway responde `400 invalid_request`.

A resposta traz os headers `x-orbita-route-alias` e `x-orbita-route-reason`, que dizem qual modelo foi escolhido e por quê. No modo simulado, o texto da resposta começa com "Resposta simulada:".

### 7. Ver o consumo (Cota do usuário e Teto da equipe)

```bash
curl -s http://127.0.0.1:8080/v1/usage -H "Authorization: Bearer $TOKEN"
```

```powershell
Invoke-RestMethod -Uri http://127.0.0.1:8080/v1/usage -Headers $h
```

No modo simulado o preço é zero, então o gasto fica em zero e o orçamento não bloqueia. Para ver o aviso a 80% e o bloqueio a 100%, rode os testes (passo 9) ou preencha preços reais no `.env`.

### 8. Casos para experimentar

| O que fazer | Resultado esperado |
|---|---|
| Pedir `"model":"orbita-premium"` com o token da Ana | `403 alias_not_allowed` (o Plano básico não permite) |
| Enviar `"stream":true` | `400 streaming_not_supported` |
| Chamar `/v1/models` sem token | `401` |
| Pedir token com um `sub` que não está no seed | `403 user_not_provisioned` ao chamar a API |
| Usar o token do Bruno (`tenant_id: acme`) | Vê só os dados do Tenant `acme`; nunca os do `vertice` |

Abra também o painel em http://127.0.0.1:18888 para ver traces e métricas (custo, tokens e latência por Tenant, Equipe e Frente).

### 9. Rodar os testes (só com Docker)

```bash
docker compose --profile tests run --rm --build tests
```

Leva cerca de 10 minutos. Termina com código de saída 0 se tudo passou. Fora do Docker: `docker compose up -d postgres migrate` e depois `dotnet test Orbita.sln` (precisa do SDK .NET).

### 10. Parar

```bash
docker compose down        # para e remove os contêineres, mantém os dados do Postgres
docker compose down -v     # também apaga os dados (volumes)
```

## Usar a Anthropic de verdade (opcional)

Exige uma chave de **API do Console da Anthropic** (uma assinatura Claude não dá acesso à API). Copie `.env.example` para `.env` e preencha `ANTHROPIC_API_KEY`, as `ORBITA_*_PROVIDER=anthropic`, os modelos e os **preços reais** (USD por milhão de tokens, conferidos na página oficial de preços). Com preço zero o orçamento nunca bloqueia. Depois rode `docker compose up --build`. A chave nunca vai para o Git.

## Documentação

| Documento | Conteúdo |
|---|---|
| [docs/decisoes-mva.md](docs/decisoes-mva.md) | Decisões fechadas do MVA (fonte de verdade) |
| [docs/arquitetura/arquitetura.md](docs/arquitetura/arquitetura.md) | Arquitetura, decisões, MVA contra 20 clientes, limites e estratégia de testes |
| [docs/arquitetura/arquitetura-orbita.html](docs/arquitetura/arquitetura-orbita.html) | Diagrama da arquitetura |
| [docs/roadmap/roadmap.md](docs/roadmap/roadmap.md) | Roadmap de 12 meses |
| [docs/flows/](docs/flows/) | Fluxos do Office e do Dev |
| [docs/adr/](docs/adr/) | ADR-001 a 004 |
| [AI-LOG.md](AI-LOG.md) | Como a IA foi usada, incluindo o que precisou ser corrigido |
| [GLOSSARY.md](GLOSSARY.md) | Vocabulário do projeto |

Os diagramas `.html` abrem direto no navegador.

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/` | Gateway (.NET): `Orbita.Gateway.Core`, `Data`, `Api` e `Orbita.Providers.*` |
| `db/` | Migrations (Flyway) e seed de desenvolvimento |
| `tests/` | Testes unitários, de integração e de arquitetura |
| `infra/` | Docker Compose e Dockerfiles |
| `openspec/` | Especificações (desenvolvimento orientado por spec) |
| `evals/` | Runner dos evals (`Orbita.Evals`) e casos em `evals/cases/` |
| `agents/`, `web/office/` | Protótipos (ainda vazios) |

## Segurança

- Nenhuma chave de API no repositório. A chave da Anthropic vem do `.env` (ignorado pelo Git) ou de `dotnet user-secrets`.
- O `/dev/token` existe só em `Development` e aceita qualquer `client_id`. Em produção a identidade vem do Keycloak.
- O conteúdo de prompts e respostas nunca é gravado na auditoria nem em logs.
- Os dados de exemplo (CPFs, e-mails) são sintéticos.
