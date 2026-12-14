# dev-cli-usage Specification

## Purpose

Define o medidor de consumo da CLI: o comando `orbita usage` e o resumo ao fim de cada revisão, lidos de `GET /v1/usage`. Atende às histórias 2 e 5 da proposta.

## ADDED Requirements

### Requirement: `orbita usage` mostra a Cota e o Teto da equipe do mês
Atende à história 2. O comando SHALL consultar `GET /v1/usage` e imprimir o período do mês (UTC) e, para a Cota e para o Teto da equipe, o gasto, o valor reservado, o limite (em USD) e o percentual. A CLI SHALL imprimir os valores como o Gateway os devolve, sem recalcular o percentual.

#### Scenario: Consumo depois de uma revisão
- **GIVEN** Ana sem consumo no mês
- **WHEN** ela roda `orbita review` com o Simulated e depois `orbita usage`
- **THEN** o gasto de Cota e Teto mostrado é o que `GET /v1/usage` devolve para Ana, e o limite da Cota é o do Plano básico

#### Scenario: Plano diferente
- **WHEN** Bruno roda `orbita usage --user bruno`
- **THEN** o limite da Cota é o do Plano premium e o Teto é o da equipe dele

#### Scenario: Saída para script
- **WHEN** o comando roda com `--json`
- **THEN** a saída padrão é o JSON de `GET /v1/usage`, sem texto adicional

### Requirement: O medidor aparece ao fim de cada revisão
Atende à história 2. Depois de entregar a revisão, a CLI SHALL consultar `GET /v1/usage` e imprimir o medidor na saída de erro, com a Cota e o Teto da equipe, e SHALL destacar o limite mais próximo quando o percentual for 80 ou mais.

#### Scenario: Revisão seguida do medidor
- **WHEN** `orbita review` termina com sucesso
- **THEN** a saída de erro traz o medidor com Cota e Teto da equipe, e a saída padrão traz só a revisão

#### Scenario: Perto do limite
- **GIVEN** a Cota de Ana em 85% depois da revisão
- **WHEN** o medidor é impresso
- **THEN** a linha da Cota traz um aviso de que o limite está próximo

### Requirement: Falha do medidor não esconde a revisão
Atende às histórias 2 e 4. Se a consulta ao medidor falhar depois de uma revisão entregue, a CLI SHALL avisar que não conseguiu ler o consumo, SHALL manter a revisão já impressa e SHALL sair com 0.

#### Scenario: `/v1/usage` fora do ar depois da revisão
- **GIVEN** uma revisão concluída
- **WHEN** a consulta ao medidor devolve `503`
- **THEN** a revisão continua na saída padrão, a CLI avisa que o medidor falhou e sai com 0

#### Scenario: Consumo em formato inesperado
- **WHEN** `GET /v1/usage` responde `200` com um corpo sem os campos esperados ou com tipos errados
- **THEN** depois de uma revisão a CLI avisa que o medidor falhou e sai com 0; no comando `orbita usage` ela informa o formato inesperado e sai com 3

### Requirement: O medidor é do próprio Usuário
Atende às histórias 2 e 5. O consumo mostrado SHALL ser o do Usuário do token, lido de `GET /v1/usage`, nunca montado pela CLI a partir de dados de outro Usuário ou Tenant.

#### Scenario: Ana e Bruno
- **GIVEN** Ana (`vertice`) e Bruno (`acme`) com consumos diferentes
- **WHEN** cada um roda `orbita usage` com o seu `--user`
- **THEN** cada um vê só o seu consumo, e o valor de um não aparece na saída do outro
