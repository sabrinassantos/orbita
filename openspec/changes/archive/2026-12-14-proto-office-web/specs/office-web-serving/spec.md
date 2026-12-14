# office-web-serving Specification

## Purpose

Define como o Gateway publica e serve a página do Office em `/office/` e como ela se apresenta como a Frente Office. Atende às histórias 4 e 5 da proposta.

## ADDED Requirements

### Requirement: O Gateway serve a página do Office em `/office/`
Atende à história 4. O Gateway SHALL servir `web/office/` como arquivos estáticos em `/office/` (`/office/` responde `index.html`), com o `Content-Type` correto de HTML, JS e CSS, em qualquer ambiente, sem exigir token.

#### Scenario: Abrir a página
- **WHEN** um navegador pede `GET /office/` sem token
- **THEN** a resposta é `200` com `text/html` e o HTML da página

#### Scenario: Arquivos de apoio
- **WHEN** a página pede `/office/office.js`, `/office/office-core.js` e `/office/office.css`
- **THEN** as respostas são `200` com `text/javascript` e `text/css`

#### Scenario: Arquivo inexistente
- **WHEN** alguém pede `/office/nao-existe.js`
- **THEN** a resposta é `404`

#### Scenario: A API continua protegida
- **WHEN** alguém pede `GET /v1/usage` sem token
- **THEN** a resposta continua `401 unauthenticated`

### Requirement: A página não depende de recurso externo
Atende à história 5. Todo arquivo de `web/office/` (`index.html`, `office.js`, `office-core.js` e `office.css`) SHALL NOT referenciar URL absoluta (`http://`, `https://` ou `//`) de outro host, nem fonte, script ou imagem de CDN. As chamadas SHALL usar só caminhos relativos ao mesmo origin.

#### Scenario: URL externa em um arquivo da página
- **WHEN** um arquivo de `web/office/` referencia `https://cdn.exemplo.com/lib.js`
- **THEN** o teste falha e nomeia o arquivo

#### Scenario: Página sem dependência externa
- **WHEN** o teste lê todos os arquivos da página
- **THEN** nenhum referencia host externo

### Requirement: A página se identifica como a Frente Office
Atende à história 4. A página SHALL pedir o token em `POST /dev/token` com `client_id` `orbita-office`, de modo que o `azp` do token mapeie para a Frente Office, e SHALL enviar o token em `Authorization: Bearer`.

#### Scenario: Pedido da página no Gateway
- **GIVEN** o Gateway em `Development` com o Simulated
- **WHEN** o fluxo da página pede o token de Ana como `orbita-office` e envia um resumo
- **THEN** a linha de auditoria do pedido traz a Frente `Office` e o Tenant `vertice`

#### Scenario: Fora de Development
- **WHEN** o Gateway roda sem `/dev/token` e a página recebe `404` ao pedir o token
- **THEN** a página mostra que o emissor de desenvolvimento está indisponível, sem tentar enviar o pedido

### Requirement: A página publicada vem do mesmo `web/office/` do repositório
Atende à história 4. O projeto `Api` SHALL incluir `web/office/` na saída de build e de publicação (uma única fonte, sem cópia na `Api`), e a imagem do Gateway SHALL servi-la sem mudança no `Dockerfile.gateway`.

#### Scenario: Imagem do compose
- **WHEN** `docker compose up --build` termina
- **THEN** `http://127.0.0.1:8080/office/` abre a página

#### Scenario: Página nova no repositório
- **WHEN** um arquivo é adicionado em `web/office/`
- **THEN** ele aparece em `/office/` depois do build, sem editar o projeto `Api`
