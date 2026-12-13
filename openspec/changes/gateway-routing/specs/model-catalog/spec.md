# Spec Delta

## MODIFIED Requirements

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
