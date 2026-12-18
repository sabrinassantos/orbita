# quality-evals Specification

## Purpose

Define os **evals de qualidade**: a execução sob demanda de casos reais pelo Gateway, avaliados por um modelo juiz com rubrica, com repetições, gate de aprovação e relatório sem conteúdo. Não substitui os testes determinísticos. Atende às histórias 1 a 3 da proposta.

## Requirements

### Requirement: Os casos são arquivos versionados com rubrica
Atende à história 3. Cada caso SHALL ser um arquivo em `evals/cases/` com `id` único, Alias de modelo avaliado, mensagem de sistema opcional, prompt, rubrica (critérios que o juiz deve conferir), a origem do caso (Frente) e, opcionalmente, verificações exatas (`must_contain` e `must_not_match`).

#### Scenario: Casos carregados
- **WHEN** o runner inicia
- **THEN** ele lista os casos de `evals/cases/` e recusa iniciar se houver `id` repetido, rubrica vazia ou alias fora do Catálogo do Gateway

### Requirement: O conjunto tem 6 casos com dados sintéticos
Atende à história 3. O conjunto SHALL ter 6 casos que cobrem: resumo sem invenção, reidentificação de CPF e e-mail, review de diff com o problema real, econômico suficiente para prompt simples, admissão de desconhecimento e formato pedido. Dados pessoais SHALL ser sintéticos.

#### Scenario: Cobertura do conjunto
- **WHEN** os casos são carregados
- **THEN** há exatamente um caso para cada um dos 6 temas

#### Scenario: Caso sem dado pessoal real
- **WHEN** um caso contém CPF
- **THEN** o CPF tem dígitos verificadores válidos e o e-mail usa `example.com`

### Requirement: Os pedidos passam pelo Gateway, na equipe `Evals`
Atende à história 2. O runner SHALL obter um token do `/dev/token` para o Usuário `Evals` (Tenant `vertice`, equipe `Evals`, Plano premium, Aplicação cliente fora da tabela de Frentes) e SHALL fazer todo pedido, do caso e do juiz, em `/v1/messages` pelo SDK oficial da Anthropic. O runner SHALL NOT referenciar `Core`, `Api` nem `Data`. O seed SHALL criar a equipe `Evals` com Teto da equipe obrigatório. O Tenant e o Usuário SHALL ter como padrão os do seed (`vertice` e o Usuário `Evals`) e PODEM ser trocados por `EVALS_TENANT` e `EVALS_USER_SUB`; vazias ou ausentes, valem os padrões. Existe para os testes automatizados rodarem num Tenant temporário, porque o gasto da equipe `Evals` do seed persiste no banco e esgota o Teto de 10 USD ao longo das execuções.

#### Scenario: Custo isolado
- **GIVEN** uma rodada concluída
- **WHEN** `GET /v1/usage` é consultado pelo Usuário `Evals`
- **THEN** o gasto está na equipe `Evals` e as equipes de Ana e Bruno não mudam

#### Scenario: Teto esgotado
- **WHEN** um pedido recebe `429 budget_exceeded`
- **THEN** a rodada para, o relatório marca "interrompida por orçamento" e o código de saída é diferente de 0

### Requirement: Verificações exatas do caso são feitas pelo runner, antes do juiz
Atende à história 3. Um caso com `must_contain` (textos que a resposta SHALL conter) ou `must_not_match` (expressões que a resposta SHALL NOT casar, como `[CPF_1]`) SHALL ser conferido pelo runner na resposta do modelo, porque o juiz também passa pelo mascaramento do Gateway e só vê marcadores. Se alguma falhar, a execução vale nota 1, sem citar valores nem a resposta, e o juiz não é chamado; se todas passarem, o juiz avalia.

#### Scenario: Valores reidentificados
- **GIVEN** o caso de PII com `must_contain` do CPF e do e-mail sintéticos
- **WHEN** a resposta do modelo traz os dois valores originais e nenhum marcador
- **THEN** a verificação passa e o juiz é chamado

#### Scenario: Marcador que sobrou ou valor ausente
- **WHEN** a resposta traz `[CPF_1]` no lugar do CPF, ou não traz o e-mail
- **THEN** a execução vale nota 1, marcada como verificação exata falhou, e nenhum pedido ao juiz é feito

#### Scenario: Rubrica sem valor literal
- **WHEN** um caso declara `must_contain`
- **THEN** a rubrica dele não cita esses valores, porque o juiz os veria mascarados

#### Scenario: Reidentificação pelo Gateway real
- **GIVEN** o Gateway real com o Simulated, que devolve o texto recebido
- **WHEN** o caso de PII roda
- **THEN** a resposta já traz o CPF e o e-mail originais (o Gateway restaura os tokens na volta) e a verificação passa

### Requirement: O juiz usa rubrica e alias diferente do avaliado
Atende à história 3. Para cada execução, o runner SHALL pedir ao juiz a nota inteira de 1 a 5 e uma justificativa, num JSON, comparando a resposta com a rubrica do caso. O alias do juiz SHALL ser diferente do avaliado: `orbita-premium` quando o avaliado é `orbita-economico`, e `orbita-economico` nos demais.

#### Scenario: Alias do juiz
- **WHEN** um caso avalia `orbita-economico`
- **THEN** o pedido do juiz usa `orbita-premium`

#### Scenario: Veredito válido
- **WHEN** o juiz responde `{"score":4,"justification":"..."}`
- **THEN** a execução fica com nota 4 e a justificativa registrada

#### Scenario: Veredito inválido
- **WHEN** o juiz responde fora do formato, com nota fora de 1 a 5 ou sem justificativa
- **THEN** a execução fica com nota 1, marcada como "veredito inválido", e aparece no relatório com o motivo (por exemplo, "a resposta não é JSON") e, se o juiz parou por `max_tokens`, a indicação de truncamento, sem citar o texto do juiz

### Requirement: Nenhum pedido envia parâmetros de amostragem
Atende à história 3. Nenhum pedido do runner, do caso ou do juiz SHALL enviar `temperature`, `top_p` nem `top_k`, que os modelos Claude 5 recusam. A estabilidade das notas SHALL vir da rubrica, das N execuções, da média e do piso por caso, e o relatório SHALL declarar que o juiz não é determinístico.

#### Scenario: Sem parâmetros de amostragem
- **WHEN** o runner faz o pedido de um caso e o do juiz
- **THEN** o corpo de nenhum dos dois contém `temperature`, `top_p` ou `top_k`

### Requirement: Cada caso roda N vezes
Atende à história 1. O runner SHALL executar cada caso N vezes (padrão 3, configurável por `EVALS_RUNS`, mínimo 1) e SHALL terminar com código de saída 0 se a rodada for aprovada e diferente de 0 se for reprovada ou interrompida.

#### Scenario: Número de execuções
- **GIVEN** `EVALS_RUNS` igual a 3 e 6 casos
- **WHEN** a rodada executa
- **THEN** há 18 execuções de caso, cada uma avaliada por uma execução do juiz

#### Scenario: Limite de vazão do Gateway
- **WHEN** o Gateway responde `429 rate_limited` a um pedido (o limite por Usuário, 30 por minuto por padrão)
- **THEN** o runner espera 20 s e repete o pedido, no máximo 4 vezes, sem contar a espera como falha de qualidade; esgotadas as repetições, a execução vale nota 1 como falha de chamada

#### Scenario: Falha de chamada
- **WHEN** o Gateway responde ao caso ou ao juiz com um erro que não é `429 budget_exceeded`
- **THEN** a execução vale nota 1, aparece no relatório como falha de chamada (com o status e o código, sem o corpo) e a rodada segue

#### Scenario: Valor inválido
- **WHEN** `EVALS_RUNS` é 0 ou não numérico
- **THEN** o runner recusa a rodada com mensagem clara e código diferente de 0

### Requirement: O gate global exige nota média e percentual mínimos
Atende à história 1. A rodada SHALL ser aprovada no gate global só se a nota média de todas as execuções for ≥ 4 **e** pelo menos 90% das execuções tiverem nota ≥ 3. Os limites (4, 90%, 3) são hipóteses calibráveis.

#### Scenario: Rodada aprovada
- **GIVEN** 18 execuções, média 4,3, com 17 de nota ≥ 3
- **WHEN** o gate é calculado
- **THEN** a rodada é aprovada e o código de saída é 0

#### Scenario: Média abaixo do gate
- **GIVEN** 18 execuções, média 3,8, todas com nota ≥ 3
- **WHEN** o gate é calculado
- **THEN** a rodada é reprovada

#### Scenario: Muitas notas baixas
- **GIVEN** média 4,1 e 15 de 18 execuções com nota ≥ 3
- **WHEN** o gate é calculado
- **THEN** a rodada é reprovada, porque 83% é menor que 90%

#### Scenario: Nota baixa isolada
- **GIVEN** 18 execuções, média 4,4, com uma única execução de nota 2 num caso de notas 5, 5 e 2
- **WHEN** o gate é calculado
- **THEN** a rodada é aprovada (17 de 18 com nota ≥ 3, e o caso tem média 4,0 e só 1 de 3 execuções abaixo de 3)

### Requirement: O piso por caso impede que a média esconda um caso fraco
Atende à história 1. Um caso SHALL reprovar o piso se sua nota média for < 3 **ou** se mais da metade das suas execuções tiver nota < 3. A rodada com qualquer caso reprovado no piso SHALL ser reprovada, mesmo que o gate global passe.

#### Scenario: Caso fraco escondido pela média
- **GIVEN** média global 4,3 e 17 de 18 execuções com nota ≥ 3, mas um caso com notas 3, 3 e 2 (média 2,67, só 1 de 3 abaixo de 3)
- **WHEN** o gate é calculado
- **THEN** a rodada é reprovada pelo piso, porque a média do caso é menor que 3, e o relatório nomeia esse caso

#### Scenario: Média do caso abaixo de 3
- **GIVEN** um caso com notas 4, 2 e 2 (média 2,67, 2 de 3 abaixo de 3)
- **WHEN** o piso é calculado
- **THEN** o caso reprova o piso

#### Scenario: Limite exato do piso
- **GIVEN** um caso com N = 4 e notas 5, 5, 2 e 2 (média 3,5, exatamente metade abaixo de 3)
- **WHEN** o piso é calculado
- **THEN** o caso passa, porque "mais da metade" exige mais de 2 de 4 execuções abaixo de 3

### Requirement: Simulado por padrão, real por escolha
Atende à história 1. O serviço `evals` do compose SHALL subir sem `ANTHROPIC_API_KEY` (o compose SHALL NOT usar `${VAR:?}` nele, porque o Compose interpola o arquivo todo, mesmo com o perfil desligado, e quebraria o `docker compose up` num clone limpo) e SHALL trazer `EVALS_ALLOW_SIMULATED` com padrão `true`. O runner SHALL ler a configuração de provedor dos aliases (`ORBITA_ECONOMICO_PROVIDER` e `ORBITA_PREMIUM_PROVIDER`, as mesmas variáveis do Gateway; vazio vale como `simulated`) e SHALL tratar a rodada como **simulada** só quando a flag `EVALS_ALLOW_SIMULATED=true` (ou o parâmetro `--allow-simulated`) estiver ligada **e** os dois aliases estiverem no Simulated. Numa rodada simulada o runner SHALL percorrer todos os casos, marcar o relatório como simulado, tratar o gate como **não aplicável** e sair com código 0 (o juiz simulado não devolve veredito, então as notas não medem qualidade). Com a flag desligada, o runner SHALL recusar a rodada, antes de qualquer pedido de caso, se algum alias não for `anthropic`, saindo com código 3 e mensagem que explica o motivo. Com a flag ligada e algum alias em provedor real, o gate SHALL valer normalmente e o relatório SHALL NOT se declarar simulado. O `.env.example` SHALL trazer o passo a passo para o modo real e para voltar ao simulado.

#### Scenario: Espera o Gateway ficar saudável
- **WHEN** o serviço `evals` é lido do `infra/docker-compose.yml`
- **THEN** ele depende do `gateway` com `condition: service_healthy`

#### Scenario: Compose sem chave
- **WHEN** `docker compose up --build` roda num clone limpo, sem `.env` e sem `ANTHROPIC_API_KEY`
- **THEN** o compose sobe sem erro de variável ausente e o serviço `evals` traz `EVALS_ALLOW_SIMULATED` com padrão `true`

#### Scenario: Rodada simulada sem chave
- **GIVEN** os dois aliases no Simulated e a flag ligada (padrão do compose)
- **WHEN** `docker compose --profile evals run --rm --build evals` roda
- **THEN** todos os casos rodam, o relatório declara que a rodada é simulada e que as notas não medem qualidade, o gate aparece como não aplicável e a saída é 0

#### Scenario: Aliases no Simulated com a flag desligada
- **WHEN** o runner roda com `EVALS_ALLOW_SIMULATED=false` e um alias não é `anthropic`
- **THEN** a rodada é recusada antes do primeiro caso, com o nome do alias na mensagem e saída 3

#### Scenario: Configuração mista
- **WHEN** um alias é `anthropic` e o outro é `simulated`, com a flag ligada ou não
- **THEN** a rodada não é tratada como simulada: com a flag desligada é recusada, e com ela ligada o gate vale

#### Scenario: Modo real
- **GIVEN** `ANTHROPIC_API_KEY`, os dois aliases em `anthropic` e `EVALS_ALLOW_SIMULATED=false`
- **WHEN** o runner roda
- **THEN** os casos e o juiz chamam o modelo real, o gate vale e o relatório não é marcado como simulado

### Requirement: O relatório mostra as notas de cada caso
Atende às histórias 1 e 3. Ao fim, o runner SHALL gravar `docs/resultados/evals-<data>.md` (a data é a do relógio local de quem roda, não UTC; se o arquivo já existir, sufixo `-2`, `-3`, sem sobrescrever) com a data, os aliases avaliados e do juiz, o modelo de cada alias no Catálogo, N, a declaração de que o juiz não é determinístico e, por caso, a nota média, as notas individuais de cada execução e a marca de reprovação no piso.

#### Scenario: Relatório gravado
- **WHEN** uma rodada termina, aprovada ou não
- **THEN** o arquivo existe, com uma linha por caso e as notas de todas as execuções

#### Scenario: Variação e piso no relatório
- **GIVEN** um caso com notas 5, 2 e 2
- **WHEN** o relatório é gerado
- **THEN** a linha do caso mostra as três notas e o marca como reprovado no piso

### Requirement: O relatório resume o gate, o custo e os limites
Atende à história 1. O relatório SHALL trazer a nota média geral, o percentual de execuções com nota ≥ 3, o resultado do gate com o motivo de cada reprovação (global, percentual ou piso do caso), as execuções com veredito inválido, o custo total em USD, os tokens e a declaração de que os limites do gate são hipóteses a calibrar na Fase 1.

#### Scenario: Gate reprovado pelo piso
- **GIVEN** média global e percentual dentro do gate, mas um caso reprovado no piso
- **WHEN** o relatório é gerado
- **THEN** o gate aparece como reprovado, com o `id` do caso como motivo

#### Scenario: Gate numa rodada simulada
- **GIVEN** uma rodada simulada
- **WHEN** o relatório é gerado
- **THEN** o gate aparece como "não se aplica (Simulated: fluxo exercitado)", sem motivos de reprovação, junto com o aviso de que as notas não medem qualidade

#### Scenario: Custo zero
- **WHEN** o custo medido da rodada é zero
- **THEN** o relatório avisa que os preços do Catálogo podem não estar preenchidos

### Requirement: O relatório e o log não gravam conteúdo
Atende à história 3. O relatório e o log do runner SHALL NOT conter o texto dos prompts nem das respostas dos modelos. A justificativa do juiz SHALL ser gravada, limitada a 500 caracteres.

#### Scenario: Conteúdo ausente
- **WHEN** o relatório e a saída do runner são inspecionados
- **THEN** nenhum prompt, resposta de modelo, chave ou token aparece neles

#### Scenario: Justificativa longa
- **WHEN** o juiz devolve uma justificativa de 800 caracteres
- **THEN** o relatório grava só os primeiros 500

### Requirement: O pipeline é coberto por teste automatizado com o Simulated
Atende às histórias 1 e 3. A lógica do runner (carga dos casos, escolha do alias do juiz, leitura do veredito, cálculo do gate, geração do relatório) SHALL ser coberta por testes automatizados que rodam no serviço `tests` sem chave; a **qualidade** das respostas SHALL NOT ser testada ali.

#### Scenario: Rodada de ponta a ponta no Simulated
- **GIVEN** o Gateway do `GatewayFactory` com o Simulated, o parâmetro de teste e um Tenant temporário com equipe de Teto de 10 USD (`EVALS_TENANT` e `EVALS_USER_SUB`)
- **WHEN** o runner executa os casos
- **THEN** ele faz pedidos do caso e do juiz com tokens desse Usuário e gera o relatório, saindo com 0 (o gate não se aplica ao Simulated), e o resultado não depende do gasto acumulado da equipe `Evals` do seed
