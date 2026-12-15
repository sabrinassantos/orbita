# Órbita

Plataforma de IA com três Frentes (Gateway, Office e Dev). Este repositório é a resposta ao desafio Tech Lead DBuilder: o **Gateway** é a camada única de acesso aos modelos, com isolamento entre Tenants, rota entre dois modelos, orçamento por equipe, auditoria imutável e mascaramento de CPF e e-mail.

## Estado do MVA

| Parte | Situação |
|---|---|
| Gateway (`src/`) | Funcional: `/v1/messages`, `/v1/models`, `/v1/usage`, rota, orçamento, auditoria, Mascaramento, observabilidade |
| Testes (`tests/`) | Unitários, de integração, de contrato (SDK da Anthropic) e de arquitetura |
| Evals (`evals/`) | Runner e 6 casos com juiz LLM, simulados por padrão (sem chave); com chave real e `EVALS_ALLOW_SIMULATED=false`, sob demanda (`docker compose --profile evals run --rm --build evals`); relatório em `docs/resultados/` |
| Protótipo Office (`web/office/`) | Página estática servida pelo Gateway em `/office/`: resume texto ou anexo, com o medidor de consumo; ver [Frente Office](#frente-office-a-página-office) |
| Protótipo Dev (`agents/`) | CLI `orbita` (`review` e `usage`) sobre o Gateway, com o SDK oficial da Anthropic, sem streaming; ver [Frente Dev](#frente-dev-a-cli-orbita) |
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

No modo simulado o compose usa **preços fictícios** por milhão de tokens (econômico 100 de entrada e 500 de saída; premium 300 e 1500; não são preços de nenhum provedor), só para o gasto aparecer e crescer no medidor. Um pedido pequeno custa cerca de US$ 0,005, e a Cota de Ana é de US$ 5, então o aviso a 80% e o bloqueio a 100% levam centenas de pedidos; os testes (passo 9) cobrem os dois de forma determinística. Para mudar os preços ou usar os reais, defina as variáveis no `.env`.

### 8. Casos para experimentar

| O que fazer | Resultado esperado |
|---|---|
| Pedir `"model":"orbita-premium"` com o token da Ana | `403 alias_not_allowed` (o Plano básico não permite) |
| Enviar `"stream":true` | `400 streaming_not_supported` |
| Chamar `/v1/models` sem token | `401` |
| Pedir token com um `sub` que não está no seed | `403 user_not_provisioned` ao chamar a API |
| Usar o token do Bruno (`tenant_id: acme`) | Vê só os dados do Tenant `acme`; nunca os do `vertice` |

Para ver traces e métricas (custo, tokens e latência por Tenant, Equipe e Frente), siga a próxima seção.

### 8.1. Ver a observabilidade no painel (Aspire)

O painel sobe junto com o `docker compose up --build` (passo 2). Não precisa de login nem de chave.

1. **Gere tráfego antes.** Envie ao menos uma mensagem (passo 6) e, se quiser ver outros resultados, um caso do passo 8 (por exemplo o `403 alias_not_allowed`). O painel só mostra o que o Gateway já processou.
2. **Abra** http://127.0.0.1:18888. Se mudou `DASHBOARD_PORT` no `.env`, use essa porta. O painel abre em **Logs estruturados**; o menu do topo tem só três abas: Logs estruturados, Rastreamentos e Métricas (os nomes seguem o idioma do navegador; em inglês: Structured, Traces, Metrics). Um aviso vermelho, "O ponto de extremidade não é protegido", é esperado em desenvolvimento e pode ser fechado.
3. **Fontes de telemetria:** no menu lateral, cada execução do Gateway aparece como `orbita-gateway-<código>` (o código muda a cada reinício do contêiner, então pode haver várias). Use **Todas as fontes**, que reúne todas.
4. **Rastreamentos:** a lista fica cheia de linhas `GET /health/ready` (o healthcheck do Docker, a cada poucos segundos). Procure as linhas **`POST /v1/messages`** e abra uma. Ela mostra as etapas do Pedido: `orbita.request`, `orbita.provider_call` (a chamada ao modelo) e `orbita.close` (fechamento: auditoria e Liquidação). O Mascaramento não aparece como etapa própria.
5. **Métricas:** na aba Métricas, escolha uma fonte `orbita-gateway-<código>` que tenha o link "Métricas" e abra o grupo `Orbita.Gateway`. A janela padrão é "Últimos 5 minutos": se nada aparecer, gere tráfego de novo. Os instrumentos são:

   | Métrica | O que mostra |
   |---|---|
   | `orbita.gateway.requests` | Pedidos fechados, por status |
   | `orbita.gateway.request.duration` | Duração do Pedido, em segundos |
   | `orbita.gateway.tokens` | Tokens de entrada e de saída |
   | `orbita.gateway.cost` | Custo em USD, calculado pelo núcleo com os preços do Catálogo |

   Cada métrica traz as dimensões `tenant_id`, `team_id` e `frente`, mais `status` (e `direction`, nos tokens), para filtrar.
6. **Logs estruturados:** mostram os registros do Gateway (linhas `pedido request_id=...`, com link para o trace). Eles não trazem o conteúdo de prompts nem de respostas.

O que esperar no **modo simulado**:

- Pedidos, tokens e latência aparecem normalmente.
- **O custo é pequeno e fictício** no modo simulado: vem dos preços fictícios do compose (mesmo motivo do passo 7), não de uma fatura.
- Para ver as Frentes separadas, gere tráfego com os dois `client_id` (`orbita-office` e `orbita-dev`), por exemplo a CLI Dev (seção abaixo).

Avisos:

- O painel é **em memória**: reiniciar o contêiner (`docker compose restart aspire-dashboard` ou `down`) apaga os dados. É preciso gerar tráfego de novo.
- Ele é anônimo e só escuta em `127.0.0.1`. É para desenvolvimento.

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

## Frente Dev: a CLI `orbita`

Revisa um diff pelo terminal, passando pelo Gateway (Rota, Reserva, Mascaramento, auditoria). Usa o SDK oficial da Anthropic apontado para o Gateway, sem streaming. O Agente de revisão é um arquivo simples, [agents/definitions/code-review.md](agents/definitions/code-review.md), que você pode ler e editar ([formato](agents/definitions/README.md)). O fluxo desenhado está em [docs/flows/fluxo-dev.html](docs/flows/fluxo-dev.html).

### Roteiro do avaliador: persona dev, modo simulado

**Persona:** Ana, desenvolvedora da Vértice (Tenant `vertice`, Plano básico). Ela revisa uma alteração sua antes de abrir o pull request.

**Pré-requisito:** o Gateway no ar em **modo simulado** (passos 1 a 3 acima). Os comandos rodam na raiz do repositório, em Git Bash, Linux ou macOS (o passo 2 tem a versão para PowerShell; o passo 5 pede Git Bash). Em modo simulado os preços são **fictícios** (ver o passo 7), então o gasto sobe um pouco a cada revisão (os valores `gasto` abaixo mudam conforme você usa) e nenhuma chave é usada.

**1. Ver o consumo antes de começar**

```bash
docker compose --profile dev-cli run --rm --build dev-cli usage
```

Resultado esperado (a primeira vez demora, por causa do build da imagem):

```text
Consumo do mês (UTC, 2026-12-01 a 2027-01-01):
  Cota            gasto US$ 0.0000 | reservado US$ 0.0000 | limite US$ 5.00 | 0%
  Teto da equipe  gasto US$ 0.0000 | reservado US$ 0.0000 | limite US$ 50.00 | 0%
```

O período é o mês corrente. O limite da **Cota** (US$ 5,00) é o do Plano básico de Ana; o **Teto da equipe** (US$ 50,00) é o da equipe dela. Os dois vêm de `GET /v1/usage`.

**2. Fazer uma alteração para revisar**

Faça no **mesmo terminal**, na raiz do repositório. O objetivo é criar um diff para a CLI revisar: num repositório limpo não há nada a revisar (a CLI responde "Não há alterações para revisar"). O comando acrescenta ao fim de um arquivo existente um comentário com um segredo de teste (`password=abc12345`, valor sintético), para o Mascaramento aparecer. A alteração fica só na sua cópia, sem commit, e é desfeita no passo 7.

```bash
echo '// senha de teste: password=abc12345' >> src/Orbita.Gateway.Core/Pipeline/Pipeline.cs
```

No PowerShell:

```powershell
Add-Content src/Orbita.Gateway.Core/Pipeline/Pipeline.cs '// senha de teste: password=abc12345'
```

**3. Pedir a revisão**

```bash
docker compose --profile dev-cli run --rm dev-cli review --diff HEAD
```

`--diff HEAD` revisa o que mudou na árvore de trabalho desde o último commit. Resultado esperado (o terminal mistura a saída padrão e a de erro):

```text
Agente 'code-review' (orbita-auto). Sem arquivos de contexto.
Resposta simulada: === DIFF ===
diff --git a/src/Orbita.Gateway.Core/Pipeline/Pipeline.cs b/src/Orbita.Gateway.Core/Pipeline/Pipeline.cs
...
+// senha de teste: password=abc12345

Consumo do mês (UTC, 2026-12-01 a 2027-01-01):
  Cota            gasto US$ 0.0004 | reservado US$ 0.0000 | limite US$ 5.00 | 0%
  Teto da equipe  gasto US$ 0.0004 | reservado US$ 0.0000 | limite US$ 50.00 | 0%
```

(O valor de `gasto` é ilustrativo: depende do tamanho do diff e dos preços fictícios.)

O que isso mostra:

- **O modelo simulado não revisa: ele devolve "Resposta simulada:" seguida do que recebeu.** Aqui isso é uma prova de que o diff chegou ao Gateway, passou pelo pipeline e voltou. A qualidade de uma revisão de verdade é medida pelos evals, com a Anthropic.
- A **revisão** vai para a saída padrão. O resumo (`Agente ... Sem arquivos de contexto.`) e o **medidor de consumo** vão para a saída de erro, por isso `review --diff HEAD > revisao.md` guarda só a revisão.
- O `password=abc12345` aparece na volta porque o Gateway **mascara antes de enviar ao modelo e restaura na resposta** (sem streaming). O passo 5 confirma o Mascaramento.

Com arquivos de contexto (só texto; binário e arquivo inexistente são recusados antes de chamar o Gateway):

```bash
docker compose --profile dev-cli run --rm dev-cli review --diff HEAD --context agents/definitions/code-review.md
```

A primeira linha passa a dizer `1 arquivo de contexto, <N> caracteres.`

**4. Ver o consumo de outra pessoa, de outro Tenant**

```bash
docker compose --profile dev-cli run --rm dev-cli usage --user bruno
```

```text
  Cota            gasto US$ 0.0000 | reservado US$ 0.0000 | limite US$ 20.00 | 0%
  Teto da equipe  gasto US$ 0.0000 | reservado US$ 0.0000 | limite US$ 30.00 | 0%
```

Bruno é do Tenant `acme` (Plano premium): limites diferentes, e nada de Ana nem da equipe dela aparece.

**5. Conferir a auditoria (Frente Dev e Mascaramento)**

```bash
docker compose exec -T postgres sh -c 'PGPASSWORD=$ORBITA_OWNER_PASSWORD psql -U orbita_owner -d orbita -c "set app.tenant_id = '\''vertice'\''" -c "select frente, status, route_reason, alias, masked_counts from audit_log where frente = '\''Dev'\'' order by timestamp desc limit 1"'
```

```text
 frente | status | route_reason |      alias       |  masked_counts
--------+--------+--------------+------------------+-----------------
 Dev    | ok     | padrao       | orbita-economico | {"password": 1}
```

A linha mostra que o Pedido contou como **Frente Dev** (a CLI se apresenta como `orbita-dev`), que a Rota escolheu o econômico (`orbita-auto` com um diff pequeno) e que **um segredo foi mascarado**. A auditoria guarda só contagens: o conteúdo do diff nunca é gravado. Para ver métricas e traces por Frente, abra o painel em http://127.0.0.1:18888.

**6. Erros que o avaliador pode provocar**

| Comando | Resultado esperado | Saída |
|---|---|---|
| `... review --diff nao-existe` | `O Git não encontrou a referência 'nao-existe' (ou o diff falhou).` | 1 |
| `... review --diff HEAD --context nao-existe.cs` | `Arquivo de contexto não encontrado: nao-existe.cs` | 1 |
| `... review` (sem `--diff`) | explica que `--diff` é obrigatório e mostra o uso | 1 |
| `... usage --user carla` | lista os usuários aceitos: `ana`, `bruno` | 1 |

A saída 2 aparece quando o **Gateway** recusa (orçamento, limite de vazão, contexto grande) e a 3 quando não há Gateway. O bloqueio por orçamento só aparece depois de muitos pedidos no modo simulado (preços fictícios, Cota de US$ 5); ele é coberto pelos testes (passo 9).

**7. Desfazer a alteração do passo 2**

```bash
git checkout -- src/Orbita.Gateway.Core/Pipeline/Pipeline.cs
```

### Detalhes

- Códigos de saída: 0 ok, 1 entrada inválida (diff vazio, referência inexistente, arquivo binário), 2 o Gateway recusou, 3 configuração ou conexão.
- O repositório é montado somente leitura em `/workspace`; `--diff <ref>` compara a referência com a árvore de trabalho, então alterações ainda não commitadas entram no diff. Um diff muito grande recebe `context_too_large` do Gateway. **No Windows**, o Git do contêiner pode ver todos os arquivos como alterados por causa de fim de linha (CRLF) e o diff de `--diff HEAD` fica enorme; use um intervalo de commits, como `--diff HEAD~1..HEAD`, que não olha a árvore de trabalho.
- Sem chave: a CLI não lê `ANTHROPIC_API_KEY`. Quem fala com o provedor é o Gateway, e o que ele usa (Simulated ou Anthropic) vem do `.env` (passo 1).
- A CLI pede o token em `/dev/token` como `orbita-dev`. Para usar um token já emitido, defina `ORBITA_TOKEN`. Outras variáveis: `ORBITA_GATEWAY_URL` (padrão `http://127.0.0.1:8080`) e `ORBITA_TIMEOUT_SECONDS` (padrão 120).
- Fora do Docker (precisa do SDK .NET e do `git`): `dotnet run --project agents/Orbita.Dev.Cli -- review --diff HEAD`.

## Frente Office: a página `/office/`

Resume uma ata ou documento com dados pessoais, passando pelo Gateway (Rota, Reserva, Mascaramento, auditoria). É uma página estática (HTML, JS e CSS de `web/office/`, sem framework, sem build e sem recurso externo), servida pelo próprio Gateway em `http://127.0.0.1:8080/office/`, sem streaming. Não precisa de chave: com o `docker compose up --build` ela opera no Simulated.

### Roteiro do avaliador: persona Office, modo simulado

**Persona:** Ana, assistente administrativa da Vértice (Tenant `vertice`, Plano básico). Ela precisa resumir uma ata que traz CPF e e-mail de participantes.

**Pré-requisito:** o Gateway no ar em **modo simulado** (passos 1 a 3 acima). Basta um navegador. Em modo simulado os preços são fictícios (ver o passo 7), então o consumo mostrado sobe um pouco a cada resumo, e o resumo é o eco `Resposta simulada: ...` do texto enviado. Com a Anthropic ligada (`.env`), o resumo é de verdade.

**1. Abrir a página e ver o consumo**

Abra `http://127.0.0.1:8080/office/`. Resultado esperado: **Ana** vem selecionada e o quadro "Consumo do mês" mostra o mês corrente (UTC) e duas linhas, **Cota** (limite US$ 5,0000, o do Plano básico) e **Teto da equipe** (limite US$ 50,0000, o da equipe dela), cada uma com gasto, reservado e percentual. Os valores vêm de `GET /v1/usage`. O botão **Resumir** está desabilitado enquanto não há texto.

**2. Resumir um texto com dados pessoais**

Cole na caixa de texto (os dados são sintéticos):

```text
Ata da reunião de 14/12. Participantes: Maria Souza (CPF 529.982.247-25, maria@example.com) e João Lima. Decisões: aprovar o orçamento do projeto. Pendência: Maria envia o contrato até sexta.
```

Clique em **Resumir**. Resultado esperado:
- o resumo aparece com o CPF e o e-mail **originais** (o Gateway os trocou por `[CPF_1]` e `[EMAIL_1]` antes do modelo e restaurou na volta; o modelo nunca viu os dados);
- abaixo do resumo, `Modelo: orbita-economico` e o `request_id` do Pedido;
- o botão fica desabilitado durante o pedido e o seletor de Usuário também;
- o quadro de consumo é atualizado.

**3. Conferir na auditoria que o Pedido foi da Frente Office e que a PII foi mascarada**

```bash
docker compose exec -T postgres sh -c 'PGPASSWORD=$ORBITA_OWNER_PASSWORD psql -U orbita_owner -d orbita -c "set app.tenant_id = '\''vertice'\''" -c "select frente, status, route_reason, alias, masked_counts from audit_log where frente = '\''Office'\'' order by timestamp desc limit 1"'
```

```text
 frente | status | route_reason |      alias       |     masked_counts
--------+--------+--------------+------------------+-----------------------
 Office | ok     | padrao       | orbita-economico | {"cpf": 1, "email": 1}
```

A página se identifica como `orbita-office`, e o Gateway deduz a **Frente Office** do token. A auditoria guarda só contagens: o texto da ata nunca é gravado.

**4. Anexar um arquivo**

Crie um arquivo `ata.txt` com o texto do passo 2, clique em **Anexar arquivo** e escolha-o. Resultado esperado: o texto aparece na caixa (lido no navegador) e o contador mostra os bytes usados de 200 000. Clique em **Resumir** e confira o mesmo resultado do passo 2. Também valem `.md` e `.csv`.

**5. Recusas do próprio navegador, sem chamar o Gateway**

| O que fazer | Resultado esperado |
|---|---|
| Anexar um `.pdf`, `.docx` ou `.png` | `Só aceito arquivos .txt, .md e .csv.` |
| Anexar um `.txt` maior que 200 KB (por exemplo, 250 KB) | `O arquivo passa de 200 KB.` |
| Anexar um `.txt` com bytes binários | `O texto não parece ser um texto legível.` |
| Apagar o texto | o botão **Resumir** volta a ficar desabilitado |

Nenhum desses casos cria linha na auditoria nem gasta Cota.

**6. Trocar de Usuário (isolamento entre Tenants)**

Escolha **Bruno** (Tenant `acme`, Plano premium). Resultado esperado: o resumo e os avisos anteriores somem, a caixa de texto continua com o que estava escrito e o quadro de consumo mostra **outros limites** (Cota do Plano premium e Teto da equipe dele), sem nenhum gasto de Ana. Resuma um texto como Bruno e volte para Ana: o gasto de cada um aparece só no próprio medidor.

**7. Recarregar a página**

Aperte F5. Resultado esperado: caixa de texto, resumo e Usuário voltam ao início (Ana). A página não guarda texto, resumo nem token no navegador.

**8. O que só aparece com a Anthropic ligada ou nos testes**

- O **bloqueio por orçamento** (`O limite de consumo do mês foi atingido...`) e o **aviso a 80%** (`Atenção: o Teto da equipe chegou a 92% do limite do mês.`) só aparecem no modo simulado depois de centenas de resumos (preços fictícios, Cota de US$ 5). Os dois são cobertos pelos testes de orçamento do Gateway (passo 9); a página só traduz os códigos `budget_exceeded` e `x-orbita-budget-warning` em mensagens em pt-BR com o `request_id`.
- Para ver o resumo real, suba o Gateway com a Anthropic (seção abaixo) e repita o passo 2. O consumo passa a mostrar gasto maior que zero.

**9. Rodar os testes da página**

```bash
docker compose --profile tests run --rm --build tests
```

Os testes `OfficeWebTests` conferem o que o Gateway serve em `/office/`, que a página não referencia recurso externo nem guarda conteúdo no navegador, e o fluxo de chamadas que ela faz (token `orbita-office`, resumo com PII restaurada, medidor por Usuário).

### Detalhes

- A página usa `orbita-auto`: um texto pequeno vai ao econômico e um grande ao premium para quem o Plano permite (Ana, no básico, cai no econômico com aviso).
- O seletor de Usuário usa o `/dev/token`, que só existe em `Development`. Fora dele a página mostra "emissor de token de desenvolvimento indisponível"; com o Keycloak (Fase 1) entra o login.
- **Limites do MVA:** sem streaming; só `.txt`, `.md` e `.csv` (`.docx`, PDF e `.xlsx` ficam no roadmap); o JavaScript não tem teste automatizado de navegador (os testes cobrem os arquivos servidos e o fluxo de chamadas, e este roteiro cobre a tela); `/dev/token` aceita qualquer `client_id`, então a Frente Office só é garantida com o Keycloak.
- Depois de mudar algo em `web/office/`, rode `docker compose up -d --build gateway` (a página é copiada para a imagem do Gateway).

## Usar a Anthropic de verdade (opcional)

Exige uma chave de **API do Console da Anthropic** (uma assinatura Claude não dá acesso à API). Copie `.env.example` para `.env` e preencha `ANTHROPIC_API_KEY`, as `ORBITA_*_PROVIDER=anthropic`, os modelos e os **preços reais** (USD por milhão de tokens, conferidos na página oficial de preços). Com preço zero o orçamento nunca bloqueia. Depois rode `docker compose up -d --build`. A chave nunca vai para o Git. O `.env.example` traz o passo a passo nos blocos **MODO SIMULADO** e **MODO REAL**.

### Trocar entre simulado e real

| | Simulado (padrão, sem chave) | Real (Anthropic) |
|---|---|---|
| Como ligar | sem `.env`, ou com as linhas de provedor e chave comentadas | `ANTHROPIC_API_KEY`, `ORBITA_*_PROVIDER=anthropic`, modelos e preços reais no `.env` |
| Office e Dev | respondem "Resposta simulada: ..." (prova o fluxo, não a qualidade) | respondem o modelo de verdade e cobram na sua chave |
| Evals | rodam sem chave e sem custo; o gate não se aplica e a saída é 0 | exigem também `EVALS_ALLOW_SIMULATED=false` no `.env`; o gate vale (custa dinheiro, sob demanda) |

- **Ao trocar de modo, rode `docker compose down -v` antes de subir de novo.** O consumo do simulado (com preços fictícios) fica gravado no banco e conta para a Cota do Plano e o Teto da equipe; sem zerar, o modo real pode responder `budget_exceeded` por um gasto que não foi real.
- Para voltar ao simulado, comente as linhas de chave e provedor no `.env` (ou apague o arquivo), rode `docker compose down -v` e suba de novo.
- Evals reais: `EVALS_ALLOW_SIMULATED=false EVALS_RUNS=1 docker compose --profile evals run --rm --build evals` (uma execução por caso reduz o custo; o padrão é 3). Com `EVALS_ALLOW_SIMULATED=false` e um alias fora de `anthropic`, a rodada é recusada com saída 3.
- A revisão do Dev e o resumo do Office usam limites de saída maiores (`max_tokens` 8000 e 4096), porque o modelo real consome parte do limite antes de escrever o texto.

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
| `agents/` | CLI `orbita` da Frente Dev (`Orbita.Dev.Cli`) e o Agente de revisão em `agents/definitions/` |
| `web/office/` | Protótipo Office (HTML, JS e CSS estáticos, servidos pelo Gateway em `/office/`) |

## Segurança

- Nenhuma chave de API no repositório. A chave da Anthropic vem do `.env` (ignorado pelo Git) ou de `dotnet user-secrets`.
- O `/dev/token` existe só em `Development` e aceita qualquer `client_id`. Em produção a identidade vem do Keycloak.
- O conteúdo de prompts e respostas nunca é gravado na auditoria nem em logs.
- Os dados de exemplo (CPFs, e-mails) são sintéticos.
