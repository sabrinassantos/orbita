# gateway-health Specification

## Purpose

Define as sondas de saúde do Gateway e a configuração por variáveis de ambiente, para que o `docker compose` e a operação saibam quando o Gateway e o banco estão prontos. Atende à história 7 da proposta.

## Requirements

### Requirement: /health/live responde sem tocar o banco
Atende à história 7. O Gateway SHALL responder `200` em `/health/live`, sem autenticação, enquanto o processo estiver de pé, sem consultar o Postgres.

#### Scenario: Banco fora do ar
- **WHEN** o Postgres está indisponível
- **THEN** `/health/live` continua devolvendo `200`

### Requirement: /health/ready depende do banco
Atende à história 7. O Gateway SHALL responder `200` em `/health/ready` só se conseguir consultar o Postgres com o papel da aplicação, e `503` caso contrário. A resposta SHALL NOT trazer tenant, dado de usuário nem segredo.

#### Scenario: Banco disponível
- **WHEN** o Postgres responde
- **THEN** `/health/ready` devolve `200`

#### Scenario: Banco indisponível
- **WHEN** o Postgres não responde
- **THEN** `/health/ready` devolve `503` sem detalhes de conexão

### Requirement: A configuração vem do ambiente
Atende à história 7. O Gateway SHALL ler a conexão com o banco, o Catálogo, a tabela `azp` → Frente e a configuração de autenticação de variáveis de ambiente (ou de arquivo de configuração sobrescrito por elas), e nenhum segredo SHALL ficar no repositório.

#### Scenario: Sobrescrita por variável
- **WHEN** a variável de ambiente da conexão do banco é definida
- **THEN** ela vence o valor do arquivo de configuração

#### Scenario: Subida pelo compose
- **WHEN** o avaliador roda `docker compose up`
- **THEN** sobem `postgres`, `migrate` (que termina com sucesso) e `gateway`, e `/health/ready` passa a devolver `200` sem nenhuma chave de provedor
