# pii-masking Specification

## Purpose

Define o **Mascaramento**: a troca de CPF, e-mail e segredos de código por tokens antes de o Pedido chegar ao Provedor, e a troca desfeita na resposta sem streaming. Atende às histórias 1 e 2 da proposta.

## Requirements

### Requirement: CPF e e-mail são mascarados antes do Provedor
Atende à história 1. O Gateway SHALL substituir todo CPF e todo e-mail do texto do Pedido (mensagens e `system`) por um token do tipo (`[CPF_1]`, `[EMAIL_1]`) antes de estimar tokens, escolher a Rota, reservar orçamento e chamar o Provedor. O Provedor SHALL receber só o texto mascarado. Esse mascaramento SHALL NOT ser opcional, por Tenant, Plano ou flag.

#### Scenario: CPF e e-mail na mensagem
- **GIVEN** Ana e o Simulated registrando o que recebe
- **WHEN** ela envia "Resuma: Maria (CPF 529.982.247-25, maria@example.com) aprovou o plano."
- **THEN** o Simulated recebe "Resuma: Maria (CPF [CPF_1], [EMAIL_1]) aprovou o plano." e nenhum dos dois valores originais

#### Scenario: Texto no system
- **WHEN** o CPF aparece no campo `system` e não em `messages`
- **THEN** ele também é mascarado

#### Scenario: Histórico com resposta anterior
- **WHEN** a mensagem `assistant` do histórico traz o CPF X e a mensagem `user` seguinte traz o mesmo CPF X
- **THEN** as duas são mascaradas com o mesmo `[CPF_1]`, e reenviar o mesmo histórico num segundo Pedido gera os mesmos tokens

#### Scenario: Valor repetido usa o mesmo token
- **WHEN** o mesmo e-mail aparece três vezes e outro e-mail aparece uma vez
- **THEN** o Provedor recebe `[EMAIL_1]` três vezes e `[EMAIL_2]` uma vez

#### Scenario: Estimador lê o texto mascarado
- **WHEN** o Pedido traz um e-mail de 30 caracteres
- **THEN** a estimativa de tokens conta o tamanho do token (`[EMAIL_1]`, 9 caracteres), e a Rota e a Reserva usam essa estimativa

### Requirement: CPF só com dígitos exige dígitos verificadores válidos
Atende à história 1. CPF **formatado** (`NNN.NNN.NNN-NN`) SHALL ser mascarado sempre, sem validar os dígitos verificadores. CPF **só com dígitos** (11 dígitos seguidos, sem dígito colado antes ou depois) SHALL ser mascarado apenas se os dígitos verificadores forem válidos e os 11 dígitos não forem todos iguais.

#### Scenario: Formatado com dígito verificador inválido
- **WHEN** o texto traz `123.456.789-00`
- **THEN** ele é mascarado como `[CPF_1]`

#### Scenario: Só dígitos, válido
- **WHEN** o texto traz `52998224725`
- **THEN** ele é mascarado como `[CPF_1]`

#### Scenario: Só dígitos, inválido
- **WHEN** o texto traz `12345678900`
- **THEN** ele não é mascarado e chega ao Provedor como está

#### Scenario: Onze dígitos iguais
- **WHEN** o texto traz `11111111111`
- **THEN** ele não é mascarado (os dígitos verificadores "batem", mas não é CPF)

#### Scenario: Sequência maior de dígitos
- **WHEN** o texto traz `529982247250` (12 dígitos) ou `a529982247253` colado a outros dígitos
- **THEN** nenhum CPF é reconhecido dentro da sequência

### Requirement: Segredos de código são mascarados atrás da flag SecretMasking
Atende à história 2. Com `SecretMasking` ligada, o Gateway SHALL mascarar chave de acesso AWS (`AKIA` seguido de 16 caracteres), chave `sk-` (`sk-` seguido de ao menos 20 caracteres de chave), bloco `-----BEGIN ... PRIVATE KEY-----` até o `-----END ... PRIVATE KEY-----` e o valor depois de `password=` (sem diferenciar maiúsculas, e mantendo o nome do campo), com os tokens `[AWS_KEY_n]`, `[API_KEY_n]`, `[PRIVATE_KEY_n]` e `[PASSWORD_n]`. Com a flag desligada, só esses segredos SHALL deixar de ser mascarados; CPF e e-mail SHALL continuar mascarados.

#### Scenario: Os quatro tipos de segredo
- **GIVEN** `SecretMasking` ligada
- **WHEN** um diff traz `AKIAIOSFODNN7EXAMPLE`, `sk-abcdefghijklmnopqrstuvwx`, um bloco de chave privada de três linhas e `password=hunter2`
- **THEN** o Provedor recebe `[AWS_KEY_1]`, `[API_KEY_1]`, `[PRIVATE_KEY_1]` e `password=[PASSWORD_1]`, e nenhum dos valores

#### Scenario: Bloco de chave privada sem o fim
- **WHEN** o texto traz `-----BEGIN RSA PRIVATE KEY-----` e o conteúdo, mas não o `END`
- **THEN** o Gateway mascara do `BEGIN` até o fim do bloco de texto em que ele aparece, em vez de deixar passar

#### Scenario: Flag desligada
- **GIVEN** `FeatureManagement__SecretMasking=false`
- **WHEN** o Pedido traz um `password=hunter2` e um CPF
- **THEN** o Provedor recebe `password=hunter2` como está e o CPF mascarado

#### Scenario: Texto parecido com segredo
- **WHEN** o texto traz `sk-curto`, `AKIA` seguido de poucos caracteres ou a palavra "password" sem `=`
- **THEN** nada é mascarado

### Requirement: O Gateway desfaz a troca na resposta sem streaming
Atende à história 1. O Gateway SHALL substituir, no texto da resposta, cada token do mapa do Pedido pelo valor original, para qualquer Provedor e sem opção por Tenant. Token que não esteja no mapa (por exemplo, `[CPF_9]` inventado pelo modelo) SHALL ficar como veio. O mapa SHALL existir só em memória durante o Pedido e SHALL NOT ser gravado em banco, log ou auditoria.

#### Scenario: Resposta com os tokens
- **GIVEN** o Simulated configurado para repetir o prompt
- **WHEN** Ana envia um texto com um CPF e um e-mail
- **THEN** a resposta `200` traz o CPF e o e-mail originais, e o Provedor só viu os tokens

#### Scenario: Token desconhecido
- **WHEN** a resposta do Provedor traz `[CPF_9]` e o mapa só tem `[CPF_1]`
- **THEN** `[CPF_9]` é entregue sem mudança

#### Scenario: Dois Pedidos não compartilham mapa
- **WHEN** o Pedido A manda o CPF X como `[CPF_1]` e, em seguida, o Pedido B de outro Usuário manda o CPF Y
- **THEN** a resposta de B restaura `[CPF_1]` como Y, nunca como X

#### Scenario: Token sem prefixo ambíguo
- **WHEN** o mapa tem `[CPF_1]` e `[CPF_10]` e a resposta traz os dois
- **THEN** cada um é restaurado para o seu valor (nenhum vira o outro por prefixo)

### Requirement: Mascaramento não grava nem registra o valor
Atende às histórias 1 e 3. O Gateway SHALL guardar na auditoria e no log só a contagem de ocorrências por tipo (`cpf`, `email`, `aws_key`, `api_key`, `private_key`, `password`) e SHALL NOT gravar o valor, o token mapeado nem qualquer trecho do texto, nem com a flag desligada.

#### Scenario: Contagem por aparição
- **WHEN** o mesmo e-mail aparece três vezes no Pedido
- **THEN** a contagem de auditoria e do log é `email` 3, embora haja um só token

#### Scenario: Log do Pedido
- **WHEN** um Pedido com dois CPFs e um e-mail é atendido
- **THEN** o log do Pedido traz `masked_cpf=2` e `masked_email=1`, e nenhum trecho do texto enviado, do CPF nem do e-mail

### Requirement: O Mascaramento é determinístico e limitado em tempo
Atende às histórias 1 e 2. A detecção SHALL depender só do texto e da flag, SHALL NOT chamar rede nem modelo e SHALL ter tempo limitado por entrada (sem expressão regular de backtracking ilimitado), para que um texto hostil não trave o Gateway.

#### Scenario: Texto patológico
- **WHEN** o Pedido traz 100 mil repetições de `a@a@a@` ou de `-----BEGIN PRIVATE KEY-----` sem fim
- **THEN** o Gateway responde dentro do limite de tempo do teste, sem `500`
