# Spec Delta

## MODIFIED Requirements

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
