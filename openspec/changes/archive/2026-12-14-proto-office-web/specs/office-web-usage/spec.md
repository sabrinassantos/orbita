# office-web-usage Specification

## Purpose

Define o seletor de Usuário de teste e o medidor de consumo (Cota e Teto da equipe) da página do Office, lidos de `GET /v1/usage`. Atende às histórias 2 e 4 da proposta.

## ADDED Requirements

### Requirement: Seletor de Usuário de teste
Atende à história 4. A página SHALL oferecer a escolha entre Ana (Tenant `vertice`, Plano básico) e Bruno (Tenant `acme`, Plano premium), com `sub` e `tenant_id` fixos do seed (tabela mínima na página, só desenvolvimento), e SHALL pedir um token novo ao trocar de Usuário, desabilitar o seletor enquanto um resumo está em andamento e descartar a resposta do medidor de um Usuário que não é mais o escolhido. Ana SHALL ser a seleção inicial. Ao trocar de Usuário, a página SHALL limpar o resumo e o aviso e recarregar o medidor.

#### Scenario: Abrir a página
- **WHEN** a página abre
- **THEN** Ana está selecionada, o token dela é pedido e o medidor de Ana aparece

#### Scenario: Trocar para Bruno
- **WHEN** a pessoa escolhe Bruno
- **THEN** o resumo anterior some, um token de Bruno é pedido e o medidor mostra a Cota do Plano premium e o Teto da equipe dele

#### Scenario: Isolamento entre Tenants
- **WHEN** Ana resume um texto e a pessoa troca para Bruno
- **THEN** o consumo mostrado de Bruno não inclui o de Ana

### Requirement: Medidor de consumo da Cota e do Teto da equipe
Atende à história 2. A página SHALL consultar `GET /v1/usage` e mostrar, para a Cota e para o Teto da equipe, o gasto, o valor reservado, o limite (em USD) e o percentual, e o mês corrente (UTC), sem recalcular o percentual. O medidor SHALL ser atualizado depois de cada resumo, com sucesso ou com recusa, e a consulta SHALL ser a leitura do Gateway (a página não guarda contador).

#### Scenario: Consumo depois de um resumo
- **GIVEN** Ana sem consumo no mês
- **WHEN** ela resume um texto com o Simulated
- **THEN** o gasto de Cota e Teto mostrado é o que `GET /v1/usage` devolve para ela

#### Scenario: Plano diferente
- **WHEN** Bruno abre o medidor
- **THEN** o limite da Cota é o do Plano premium

#### Scenario: Falha ao consultar o consumo
- **WHEN** `GET /v1/usage` falha
- **THEN** o medidor mostra "consumo indisponível" e o resumo, se houver, continua visível

### Requirement: Destaque do limite mais próximo
Atende à história 2. A página SHALL destacar visualmente **só** o limite com maior percentual (um por vez) quando ele for igual ou maior que 80 (o padrão de aviso do Gateway; o Gateway não expõe o limiar, então a página usa uma constante própria, limite conhecido do MVA) e SHALL usar texto além da cor para o destaque.

#### Scenario: Teto perto do limite
- **WHEN** `team_cap.percent` é 92
- **THEN** o Teto da equipe aparece destacado, com o texto "92%" e a indicação de limite próximo

#### Scenario: Consumo baixo
- **WHEN** os dois percentuais são menores que 80
- **THEN** nenhum destaque aparece

### Requirement: Acessibilidade mínima
Atende à história 4. A página SHALL usar rótulos associados aos campos, ter foco visível, anunciar o resumo e as mensagens de erro em região `aria-live` e funcionar só com o teclado.

#### Scenario: Erro anunciado
- **WHEN** um pedido é recusado
- **THEN** a mensagem aparece em uma região `aria-live="polite"` ou `role="alert"`
