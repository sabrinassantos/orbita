# budget-enforcement Specification

## Purpose

Define o orçamento do Gateway: a **Reserva** que separa o valor estimado de um Pedido da **Cota** do Usuário e do **Teto da equipe** antes de chamar o Provedor, a **Liquidação** pelo custo real, o aviso e o bloqueio por limite, a validade da Reserva e a flag `BudgetBlocking`. Atende às histórias 1 e 2 da proposta.

## Requirements

### Requirement: Todo Pedido reserva orçamento antes de chamar o Provedor
Atende às histórias 1 e 2. Depois da Rota e da checagem de tamanho de entrada, o Gateway SHALL criar uma Reserva no valor de `tokens de entrada estimados × preço de entrada + max_tokens × preço de saída` do alias final, com os preços do Catálogo e o estimador único, e SHALL só chamar o Provedor se a Reserva couber. A Reserva SHALL registrar o Tenant, a Equipe, o Usuário, o `request_id`, o valor, a validade e o mês de criação.

#### Scenario: Reserva criada antes do Provedor
- **GIVEN** Ana, com orçamento sobrando, e um catálogo de teste com preços diferentes de zero
- **WHEN** ela envia um pedido e o Simulated, ao ser chamado, consulta o banco
- **THEN** já existe uma Reserva em aberto de Ana com o valor calculado pela fórmula

#### Scenario: Valor da Reserva
- **GIVEN** `orbita-economico` com entrada de 1 USD e saída de 5 USD por milhão de tokens, prompt estimado em 1.000 tokens e `max_tokens` de 500
- **WHEN** o pedido é aceito
- **THEN** a Reserva vale `0,001 + 0,0025 = 0,0035` USD

#### Scenario: Erro antes da Reserva não reserva
- **WHEN** o pedido falha por `unknown_model`, `alias_not_allowed`, `context_too_large` ou `streaming_not_supported`
- **THEN** nenhuma Reserva é criada

### Requirement: Reserva e checagem são atômicas sob concorrência
Atende à história 2. Na mesma transação, com o tenant definido nela (ADR-002), o Gateway SHALL travar a linha de saldo da Equipe, somar o gasto liquidado e as Reservas vigentes do mês, conferir a Cota e o Teto da equipe e inserir a Reserva. Se não couber em um dos dois, a transação SHALL ser desfeita, sem Reserva parcial. Ler o saldo e escrever depois, em passos separados, SHALL NOT ser usado.

#### Scenario: Teto da equipe sob concorrência
- **GIVEN** uma Equipe cujo Teto comporta exatamente 5 Reservas de um valor fixo e Cotas folgadas
- **WHEN** 20 pedidos paralelos dos Usuários da Equipe chegam
- **THEN** exatamente 5 recebem `200` e 15 recebem `429 budget_exceeded`, e a soma das Reservas nunca passa do Teto

#### Scenario: Cota sob concorrência
- **GIVEN** um Usuário cuja Cota comporta exatamente 5 Reservas e um Teto da equipe folgado
- **WHEN** 20 pedidos paralelos do Usuário chegam (com os limites de vazão acima do necessário)
- **THEN** exatamente 5 recebem `200` e 15 recebem `429 budget_exceeded`

#### Scenario: Banco real
- **WHEN** a suíte de concorrência roda
- **THEN** ela usa o Postgres do compose (com RLS e bloqueio de linha reais), nunca InMemory nem SQLite

### Requirement: Reserva acima do limite é bloqueada
Atende à história 1. Se a Reserva fizesse o gasto do mês (liquidado mais Reservas vigentes) passar de 100% da Cota ou do Teto da equipe, o Gateway SHALL devolver `429 budget_exceeded` sem chamar o Provedor e sem deixar Reserva. A resposta SHALL dizer, no corpo, qual limite barrou (`quota` ou `team_cap`) e SHALL NOT trazer `retry-after`. Reserva que fecha exatamente em 100% SHALL ser aceita.

#### Scenario: Teto da equipe esgotado por dois Usuários
- **GIVEN** Ana e outro Usuário da mesma Equipe, cada um com Cota individual sobrando, e um Teto que só comporta os dois pedidos
- **WHEN** os dois gastam o Teto e Ana envia mais um pedido
- **THEN** a resposta é `429` com `error.code: budget_exceeded`, o limite barrado é `team_cap` e o Simulated registra zero chamadas novas

#### Scenario: Cota esgotada com Teto sobrando
- **GIVEN** um Usuário com Cota esgotada e a Equipe com Teto folgado
- **WHEN** ele envia um pedido
- **THEN** a resposta é `429 budget_exceeded` com o limite barrado `quota`

#### Scenario: Exatamente 100%
- **GIVEN** um saldo igual ao valor da Reserva
- **WHEN** o pedido chega
- **THEN** a resposta é `200`

#### Scenario: Equipe de outro Tenant não interfere
- **GIVEN** a Equipe de `acme` com o Teto esgotado
- **WHEN** Ana (`vertice`) envia um pedido
- **THEN** a resposta é `200`

### Requirement: Aviso a 80% do limite mais próximo
Atende à história 1. Quando, contando a Reserva do próprio pedido, o gasto do mês chegar a 80% ou mais da Cota ou do Teto da equipe, mas sem passar de 100%, o Gateway SHALL responder normalmente e acrescentar o header `x-orbita-budget-warning` com o limite mais próximo e o percentual inteiro (por exemplo, `team_cap=92`). Abaixo de 80% o header SHALL estar ausente. Os percentuais de aviso e de bloqueio SHALL vir de configuração.

#### Scenario: Aviso pela Cota
- **GIVEN** Ana com 85% da Cota comprometidos depois da Reserva e o Teto da equipe em 10%
- **WHEN** o pedido é aceito
- **THEN** a resposta é `200` com `x-orbita-budget-warning: quota=85`

#### Scenario: Aviso pelo limite mais próximo
- **GIVEN** a Cota em 82% e o Teto da equipe em 95% depois da Reserva
- **WHEN** o pedido é aceito
- **THEN** o header é `team_cap=95`

#### Scenario: Abaixo de 80%
- **WHEN** o gasto comprometido fica em 79%
- **THEN** a resposta não tem `x-orbita-budget-warning`

#### Scenario: Percentual em configuração
- **GIVEN** o percentual de aviso configurado em 50
- **WHEN** o gasto comprometido chega a 50%
- **THEN** a resposta traz o aviso

### Requirement: A flag BudgetBlocking troca o bloqueio por aviso
Atende à história 1. O Gateway SHALL consultar `IFeatureFlags` com `Feature.BudgetBlocking` a cada pedido. Ligada (padrão), vale o requisito de bloqueio. Desligada, o pedido que passaria de 100% SHALL seguir para o Provedor com a Reserva registrada e o header `x-orbita-budget-warning` (com percentual acima de 100), sem `429`. A flag SHALL NOT afetar os limites de vazão.

#### Scenario: Flag desligada
- **GIVEN** `BudgetBlocking` falsa e o Teto da equipe esgotado
- **WHEN** Ana envia um pedido
- **THEN** a resposta é `200` com `x-orbita-budget-warning: team_cap=<percentual acima de 100>` e a Reserva existe

#### Scenario: Flag ligada
- **GIVEN** `BudgetBlocking` verdadeira e o mesmo estado
- **WHEN** Ana envia um pedido
- **THEN** a resposta é `429 budget_exceeded`

#### Scenario: Limites de vazão seguem valendo
- **GIVEN** `BudgetBlocking` falsa e o limite de simultâneos do Usuário atingido
- **WHEN** ele envia outro pedido
- **THEN** a resposta é `429 concurrency_limit_exceeded`

### Requirement: A Liquidação troca a Reserva pelo custo real
Atende às histórias 2 e 3 (e à história 3 da change `gateway-audit-pii`). Depois da resposta do Provedor, o Gateway SHALL liquidar a Reserva pelo custo calculado pelo núcleo com os preços do Catálogo e o uso normalizado, e SHALL contar o gasto no mês da criação da Reserva. A Liquidação SHALL ser gravada na mesma transação da linha de auditoria do Pedido (capacidade `audit-trail`): ou as duas existem, ou nenhuma. Tokens de cache devolvidos pelo Provedor SHALL ser cobrados pelo preço de entrada, com um aviso em log (só metadados). O custo SHALL NOT ser calculado pelo adaptador.

#### Scenario: Diferença devolvida
- **GIVEN** uma Reserva de 0,0035 USD e uma resposta que custou 0,0010 USD
- **WHEN** a Liquidação roda
- **THEN** a Reserva deixa de contar como reservada, o gasto do mês sobe 0,0010 e o saldo disponível sobe 0,0025

#### Scenario: Custo vem do núcleo
- **GIVEN** um Simulated que reporta o uso em contadores próprios
- **WHEN** o pedido é liquidado
- **THEN** o custo é o dos tokens normalizados vezes os preços do Catálogo

#### Scenario: Tokens de cache
- **GIVEN** um Provedor que devolve tokens de cache
- **WHEN** o pedido é liquidado
- **THEN** esses tokens são cobrados pelo preço de entrada e o log traz um aviso sem conteúdo

#### Scenario: Liquidação duas vezes
- **WHEN** a Liquidação da mesma Reserva é pedida duas vezes, com valores diferentes
- **THEN** o gasto é contado uma só vez, com o primeiro valor

#### Scenario: Liquidação depois da liberação
- **GIVEN** uma Reserva já liberada
- **WHEN** a Liquidação é pedida
- **THEN** nada muda: o gasto não é contado e a Reserva continua liberada

#### Scenario: Liberação depois da Liquidação
- **WHEN** a Reserva liquidada é liberada
- **THEN** o gasto liquidado continua contado

#### Scenario: Liquidação de Reserva vencida
- **GIVEN** uma Reserva em aberto cuja validade já passou, e o saldo dela já liberado para outros pedidos
- **WHEN** a Liquidação chega (Provedor lento demais para a validade)
- **THEN** o custo real é contado no mês da Reserva, porque a resposta já foi paga; o Teto pode ser ultrapassado por esse valor, e isso é limite declarado do MVA (a validação de inicialização existe para tornar o caso raro)

#### Scenario: Liquidação e auditoria juntas
- **GIVEN** uma falha injetada no insert da auditoria
- **WHEN** a Liquidação do pedido é gravada
- **THEN** o gasto não é contado e a Reserva continua em aberto até vencer, em vez de o gasto existir sem linha de auditoria

#### Scenario: Auditoria registra o custo liquidado
- **WHEN** um pedido atendido é liquidado
- **THEN** o custo da linha de auditoria é igual ao `settled_usd` da Reserva

### Requirement: Falha libera a Reserva
Atende às histórias 2 e 3. Se o pedido terminar sem Liquidação (erro do Provedor, timeout, exceção do adaptador ou cancelamento do cliente), o Gateway SHALL liberar a Reserva, sem contar gasto, e SHALL gravar a liberação na mesma transação da linha de auditoria do desfecho (status `erro`). Se essa transação falhar, a Reserva SHALL continuar em aberto até vencer e o Pedido segue a regra de falha da capacidade `audit-trail` (o erro original é devolvido, com uma segunda tentativa e a contingência).

#### Scenario: Erro do Provedor
- **GIVEN** o Simulated configurado para falhar com `provider_error`
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `502` e, depois dela, o saldo de Ana e da Equipe é igual ao de antes do pedido, e há uma linha de auditoria `erro`

#### Scenario: Cancelamento do cliente
- **WHEN** o cliente cancela o pedido enquanto o Provedor responde
- **THEN** a Reserva é liberada, o saldo volta ao valor anterior e há uma linha de auditoria `erro` com `error_code` `client_cancelled`

#### Scenario: Liberação sem a auditoria
- **GIVEN** uma falha injetada no insert da auditoria e o Simulated falhando com `provider_error`
- **WHEN** o pedido termina
- **THEN** a resposta é `502 provider_error` (o erro original, não `503`) e a Reserva libera o saldo ao vencer

### Requirement: Toda Reserva tem validade e a vencida é ignorada
Atende à história 2. Toda Reserva SHALL ter validade configurável (padrão de 5 minutos). Ao calcular o saldo e os limites de vazão, uma Reserva vencida SHALL ser ignorada. O Gateway SHALL NOT depender de rotina em segundo plano para liberar saldo. Na inicialização, o Gateway SHALL falhar, nomeando as opções, se a validade não for maior que o tempo máximo da chamada ao Provedor (incluindo o retry e a espera) mais uma margem configurável.

#### Scenario: Queda do Gateway com Reserva pendente
- **GIVEN** uma Reserva em aberto sem Liquidação, deixada por uma instância que caiu
- **WHEN** o relógio passa da validade da Reserva
- **THEN** o saldo da Equipe e da Cota volta a ignorá-la e um pedido que antes seria barrado é aceito

#### Scenario: Reserva ainda vigente
- **WHEN** a mesma Reserva ainda não venceu
- **THEN** ela continua contando e o pedido que não cabe é barrado

#### Scenario: Validade menor que o timeout
- **GIVEN** a validade da Reserva de 30 segundos e o tempo máximo da chamada de 60 segundos
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha com mensagem que cita as duas opções

### Requirement: O mês de orçamento é UTC e a Reserva fica no mês em que nasceu
Atende à história 2. O mês SHALL ir do dia 1 às 00:00 UTC ao dia 1 do mês seguinte às 00:00 UTC. A Reserva e a sua Liquidação SHALL contar no mês em que a Reserva foi criada, mesmo que a Liquidação ocorra depois da virada. O gasto SHALL NOT migrar de mês.

#### Scenario: Reserva cruza a virada
- **GIVEN** uma Reserva criada em 31/12 às 23:59:58 UTC e liquidada em 01/01 às 00:00:03 UTC (relógio de teste)
- **WHEN** se consulta o gasto de dezembro e de janeiro
- **THEN** o custo real está só em dezembro e janeiro começa com gasto zero

#### Scenario: Mês novo zera o gasto
- **GIVEN** a Cota e o Teto esgotados em dezembro
- **WHEN** um pedido chega em 01/01 às 00:00:01 UTC
- **THEN** a resposta é `200`

### Requirement: Reservas e gasto têm isolamento por Tenant
Atende às histórias 2 e 5. A tabela de Reservas SHALL ter `tenant_id`, RLS ativo e forçado, e o papel da aplicação SHALL ter só os privilégios necessários (inserir, ler, atualizar o estado da própria Reserva; sem apagar).

#### Scenario: Reservas de outro Tenant
- **GIVEN** uma Reserva de Bruno (`acme`)
- **WHEN** uma conexão com o tenant `vertice` consulta as Reservas
- **THEN** nenhuma linha de `acme` é visível

#### Scenario: Gravação em outro Tenant
- **GIVEN** a sessão definida para `vertice`
- **WHEN** se tenta inserir uma Reserva com `tenant_id` de `acme`
- **THEN** o banco recusa a gravação

#### Scenario: Papel da aplicação não apaga
- **WHEN** o papel da aplicação tenta `DELETE` na tabela de Reservas
- **THEN** o banco nega o comando
