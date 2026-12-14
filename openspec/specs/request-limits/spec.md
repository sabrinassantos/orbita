# request-limits Specification

## Purpose

Define os dois limites de vazão por Usuário do Gateway, o rate limit e o limite de pedidos simultâneos, calculados no Postgres sem estado em memória, e a ordem em que são checados em relação ao orçamento. Atende à história 4 da proposta.

## Requirements

### Requirement: Rate limit por Usuário
Atende à história 4. O Gateway SHALL contar as Reservas criadas pelo Usuário nos últimos 60 segundos e, se a contagem já for igual ou maior que o limite configurado (padrão igual para todos os Usuários), SHALL devolver `429 rate_limited` com o header `retry-after` (segundos inteiros, no mínimo 1, até a Reserva mais antiga da janela sair dela), sem chamar o Provedor.

#### Scenario: Passou do limite na janela
- **GIVEN** o limite configurado em 3 por minuto e três pedidos de Ana aceitos nos últimos 60 segundos
- **WHEN** Ana envia o quarto pedido
- **THEN** a resposta é `429` com `error.code: rate_limited`, `retry-after` maior ou igual a 1 e o Simulated registra zero chamadas novas

#### Scenario: A janela anda
- **GIVEN** o mesmo estado e o relógio de teste 61 segundos adiante
- **WHEN** Ana envia um pedido
- **THEN** a resposta é `200`

#### Scenario: Só conta o próprio Usuário
- **GIVEN** Ana no limite
- **WHEN** outro Usuário, da mesma Equipe ou de outro Tenant, envia um pedido
- **THEN** a resposta é `200`

### Requirement: Limite de pedidos simultâneos por Usuário
Atende à história 4. O Gateway SHALL contar as Reservas do Usuário que estão em aberto (sem Liquidação nem liberação) e vigentes. Se a contagem já for igual ou maior que o limite configurado (padrão, por exemplo, 5), SHALL devolver `429 concurrency_limit_exceeded` sem chamar o Provedor.

#### Scenario: Pedidos em andamento
- **GIVEN** o limite em 2 e o Simulated com atraso, com dois pedidos de Ana em andamento
- **WHEN** Ana envia o terceiro
- **THEN** a resposta é `429` com `error.code: concurrency_limit_exceeded`

#### Scenario: Pedido terminado libera a vaga
- **WHEN** um dos pedidos em andamento termina
- **THEN** um novo pedido de Ana é aceito

#### Scenario: Reserva vencida não conta
- **GIVEN** uma Reserva em aberto e vencida de Ana
- **WHEN** Ana envia um pedido no limite
- **THEN** a Reserva vencida é ignorada na contagem

### Requirement: Ordem das checagens e pedido barrado não consome saldo
Atende às histórias 1 e 4. As checagens SHALL ocorrer na ordem rate limit, simultâneos, orçamento. O pedido barrado por qualquer uma SHALL NOT criar Reserva nem chamar o Provedor, e SHALL NOT contar na janela do rate limit.

#### Scenario: Rate limit antes do orçamento
- **GIVEN** Ana acima do rate limit e com o Teto esgotado
- **WHEN** ela envia um pedido
- **THEN** a resposta é `429 rate_limited`, e não `budget_exceeded`

#### Scenario: Simultâneos antes do orçamento
- **GIVEN** Ana no limite de simultâneos e com o Teto esgotado
- **WHEN** ela envia um pedido
- **THEN** a resposta é `429 concurrency_limit_exceeded`

#### Scenario: Barrado não vira Reserva
- **WHEN** um pedido é barrado por `rate_limited`
- **THEN** a contagem de Reservas do Usuário não muda

### Requirement: Os limites vêm da configuração, são iguais para todos e distintos dos outros 429
Atende à história 4. O limite por minuto, o limite de simultâneos e a janela SHALL vir de configuração, com o mesmo valor para todos os Tenants, Planos e Usuários. Os códigos `rate_limited`, `concurrency_limit_exceeded`, `budget_exceeded` e `provider_rate_limited` SHALL ser distintos, para o cliente saber quem limitou. Limite menor que 1 SHALL impedir a inicialização.

#### Scenario: Quatro 429 distintos
- **WHEN** cada uma das quatro condições ocorre
- **THEN** cada resposta traz um `error.code` diferente e o header `x-orbita-error-code` correspondente

#### Scenario: Limite inválido
- **GIVEN** o limite de simultâneos configurado em 0
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha citando a opção

### Requirement: Os limites não dependem de estado do processo
Atende à história 4. As contagens SHALL ser calculadas no banco, na transação do pedido, com o tenant definido. O Gateway SHALL NOT manter contador ou cache em memória entre pedidos. Sob concorrência pesada a contagem MAY passar do limite por uma folga de até o número de pedidos paralelos; essa folga é limite conhecido do MVA.

#### Scenario: Duas instâncias do Gateway
- **GIVEN** duas instâncias sobre o mesmo banco e o limite em 3
- **WHEN** três pedidos de Ana vão para a primeira e o quarto vai para a segunda
- **THEN** o quarto recebe `429 rate_limited`

#### Scenario: Folga sob concorrência
- **GIVEN** o limite de simultâneos em 5 e 20 pedidos paralelos de Ana
- **WHEN** todos chegam ao mesmo tempo
- **THEN** pelo menos 5 são aceitos, no máximo 20 e o restante recebe `429 concurrency_limit_exceeded`; o teste não exige exatidão

#### Scenario: Pedido barrado grava o motivo no log
- **WHEN** um pedido é barrado
- **THEN** o log estruturado do pedido traz `status=429` e o código, sem conteúdo de prompt
