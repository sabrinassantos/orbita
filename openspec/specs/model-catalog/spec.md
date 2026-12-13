# model-catalog Specification

## Purpose

Define o Catálogo global de Aliases de modelo, mantido em configuração, e o `GET /v1/models`, que lista só os aliases permitidos pelo Plano do Usuário. Atende às histórias 2 e 6 da proposta.

## Requirements

### Requirement: O Catálogo é global e vem da configuração
Atende à história 6. O Catálogo SHALL listar, por Alias de modelo, o Provedor, o modelo no Provedor, o preço por milhão de tokens de entrada e de saída, a data da consulta do preço e `MaxInputTokens`. Ele SHALL ser o mesmo para todos os Tenants; só a política de aliases (Plano) é por Tenant. Os aliases do MVA SHALL ser `orbita-economico` e `orbita-premium`.

#### Scenario: Catálogo carregado
- **WHEN** o Gateway inicia com a configuração padrão
- **THEN** o Catálogo tem `orbita-economico` e `orbita-premium`, cada um com Provedor, modelo no Provedor, preços e `MaxInputTokens`

#### Scenario: Troca de provedor de um alias
- **WHEN** a configuração muda o Provedor e o modelo de `orbita-premium`
- **THEN** o Gateway passa a usar o novo Provedor sem alteração de código

### Requirement: Catálogo inválido impede a inicialização
Atende à história 6. O Gateway SHALL falhar na inicialização se um alias apontar para um Provedor sem adaptador registrado, se faltar preço ou `MaxInputTokens`, ou se houver alias duplicado. Preço marcado "a preencher" SHALL ser aceito em desenvolvimento e SHALL gerar aviso no log.

#### Scenario: Provedor sem adaptador
- **WHEN** um alias aponta para `openai` e nenhum adaptador `openai` está registrado
- **THEN** a inicialização falha com mensagem que nomeia o alias

#### Scenario: Preço a preencher
- **WHEN** um preço está marcado "a preencher"
- **THEN** o Gateway inicia e registra um aviso, sem expor valores secretos

### Requirement: GET /v1/models lista só os aliases do Plano
Atende à história 3. O Gateway SHALL responder `GET /v1/models` a um Usuário autenticado com os Aliases de modelo permitidos pelo seu Plano, no formato de lista de modelos da Anthropic, usando o alias como `id`, mais o alias reservado `orbita-auto`, que não depende do Plano. O resultado SHALL vir do Plano no banco, nunca do token.

#### Scenario: Plano básico
- **WHEN** Ana lista os modelos
- **THEN** a resposta traz `orbita-auto` e `orbita-economico`, e não traz `orbita-premium`

#### Scenario: Plano premium
- **WHEN** Bruno lista os modelos
- **THEN** a resposta traz `orbita-auto`, `orbita-economico` e `orbita-premium`

#### Scenario: Isolamento entre Tenants
- **GIVEN** o Plano premium de `acme` com mais aliases que o básico de `vertice`
- **WHEN** Ana consulta
- **THEN** ela nunca vê os aliases do Plano de Bruno

#### Scenario: Sem autenticação
- **WHEN** a lista é pedida sem token
- **THEN** a resposta é `401`

### Requirement: O custo é calculado pelo núcleo com os preços do Catálogo
Atende à história 6. O custo de um Pedido SHALL ser calculado pelo núcleo a partir dos tokens normalizados e dos preços do Catálogo, nunca pelo adaptador.

#### Scenario: Custo do Simulated
- **GIVEN** `orbita-economico` com preço de entrada e de saída conhecidos no teste e uso de 1.000 tokens de entrada e 500 de saída
- **WHEN** o núcleo calcula o custo
- **THEN** o valor é `1000 × entrada / 1.000.000 + 500 × saída / 1.000.000`, mesmo que o Simulated devolva um custo diferente
