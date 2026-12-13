# gateway-auth Specification

## Purpose

Define como o Gateway autentica uma Aplicação cliente por JWT, identifica o Tenant, o Usuário e a Frente a partir do token assinado, e como emite tokens de teste em desenvolvimento. Atende à história 3 da proposta.

## Requirements

### Requirement: O token é validado por configuração
Atende à história 3. O Gateway SHALL aceitar só access token JWT assinado com RS256, validando assinatura, `iss`, `aud`, `exp` e `nbf`, com tolerância de relógio pequena e configurável. `Authority`/`Audience` ou a chave pública SHALL ser configuráveis, e o Gateway SHALL ter um único caminho de validação.

#### Scenario: Token válido
- **WHEN** o token tem assinatura, `iss`, `aud` (`orbita-gateway`), `exp` e `nbf` válidos
- **THEN** o pedido segue para o pipeline

#### Scenario: Token recusado
- **WHEN** o token está expirado, ainda não vigente, com `iss` ou `aud` errados, assinado por outra chave, com `alg` diferente de RS256 (inclusive HS256 e `none`) ou ausente
- **THEN** a resposta é `401` com `error.code: unauthenticated` e o pedido não chega ao banco

#### Scenario: Troca de emissor só por configuração
- **GIVEN** dois emissores de teste com `iss`, `aud` e chaves diferentes
- **WHEN** a mesma suíte roda configurada com cada um
- **THEN** a suíte passa nos dois sem mudar código

### Requirement: O token chega por Authorization ou x-api-key
Atende à história 3. O Gateway SHALL aceitar o mesmo token em `Authorization: Bearer` e em `x-api-key`, para o SDK oficial da Anthropic funcionar sem adaptação.

#### Scenario: Token no x-api-key
- **WHEN** o pedido traz o token válido só em `x-api-key`
- **THEN** o pedido é autenticado como se viesse em `Authorization`

#### Scenario: Sem nenhum dos dois headers
- **WHEN** o pedido não traz token
- **THEN** a resposta é `401`

### Requirement: O Tenant vem só do token
Atende às histórias 3 e 4. O Gateway SHALL ler o `tenant_id` do claim do token (nome mapeável por configuração) e SHALL ignorar qualquer `tenant_id` em header, query ou corpo.

#### Scenario: Header de tenant forjado
- **GIVEN** um token do tenant `acme`
- **WHEN** o pedido traz o header `x-tenant-id: vertice`
- **THEN** o pedido é processado como `acme`

#### Scenario: Token sem tenant_id
- **WHEN** o token é válido mas não traz o claim de tenant
- **THEN** a resposta é `401`

### Requirement: O Usuário é identificado pelo sub e deve estar provisionado
Atende à história 3. O Gateway SHALL tratar o `sub` como identificador opaco do Usuário e consultar a Equipe e o Plano no Postgres, nunca no token. Um `sub` sem linha na tabela de usuários do Tenant SHALL ser recusado com `403 user_not_provisioned`, e o Gateway não cria usuários.

#### Scenario: Usuário desconhecido
- **WHEN** o token é válido, o `tenant_id` existe e o `sub` não está em `users`
- **THEN** a resposta é `403` com `error.code: user_not_provisioned` e nenhuma linha de `users` é criada

#### Scenario: Plano alterado sem reemitir o token
- **GIVEN** um token já emitido para Ana
- **WHEN** o Plano dela muda no banco
- **THEN** o pedido seguinte usa o novo Plano

#### Scenario: Sub de outro tenant
- **WHEN** o `sub` de Bruno (`acme`) chega com o `tenant_id` de `vertice`
- **THEN** a resposta é `403 user_not_provisioned`

#### Scenario: Outro Tenant é indistinguível de usuário inexistente
- **GIVEN** a resposta ao `sub` de Bruno (`acme`) com o `tenant_id` de `vertice`, e a resposta a um `sub` que não existe em nenhum Tenant
- **WHEN** as duas respostas são comparadas
- **THEN** status, `error.code`, `error.type`, mensagem e headers são iguais, exceto o `request_id`, e nada na resposta confirma que o `sub` existe em outro Tenant

### Requirement: A Frente vem do azp
Atende à história 3. O Gateway SHALL derivar a Frente do claim `azp` por uma tabela em configuração (`orbita-office` → Office, `orbita-dev` → Dev). Um `azp` fora da tabela, ou ausente, SHALL ser aceito com Frente nula, e a Frente SHALL ficar no contexto do pedido.

#### Scenario: Aplicação conhecida
- **WHEN** o token traz `azp: orbita-office`
- **THEN** o contexto do pedido tem a Frente Office

#### Scenario: Aplicação desconhecida
- **WHEN** o token traz `azp: claude-code` e todo o resto é válido
- **THEN** o pedido é aceito e a Frente é nula

### Requirement: O token de teste só existe em desenvolvimento
Atende à história 3. O endpoint `/dev/token` SHALL existir só no ambiente de desenvolvimento, emitir JWT RS256 para um `sub`, `tenant_id` e `client_id` informados (gravado no `azp`) e não existir em nenhum outro ambiente. O token não SHALL conter dado pessoal, equipe nem Plano.

#### Scenario: Ambiente de desenvolvimento
- **WHEN** `/dev/token` é chamado para o `sub` fixo de Ana, tenant `vertice` e `client_id: orbita-dev`
- **THEN** o token devolvido é aceito pelo Gateway e traz `azp: orbita-dev`

#### Scenario: Outro ambiente
- **WHEN** o Gateway roda fora de desenvolvimento
- **THEN** `/dev/token` devolve `404`

#### Scenario: Chave não configurada fora de desenvolvimento
- **WHEN** o Gateway inicia fora de desenvolvimento sem chave pública ou `Authority`
- **THEN** o processo falha na inicialização
