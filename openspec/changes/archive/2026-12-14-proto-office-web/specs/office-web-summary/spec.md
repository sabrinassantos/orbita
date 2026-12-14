# office-web-summary Specification

## Purpose

Define o fluxo de resumir um texto na página do Office: entrada (colar ou anexar), validações no navegador, o pedido sem streaming ao Gateway, o resumo com a PII restaurada, avisos e erros legíveis. Atende às histórias 1, 3 e 5 da proposta.

## ADDED Requirements

### Requirement: Resumir um texto colado ou anexado
Atende à história 1. A página SHALL permitir colar um texto ou anexar um arquivo `.txt`, `.md` ou `.csv`, ler o conteúdo no navegador (UTF-8) e enviar `POST /v1/messages` com o alias `orbita-auto`, `stream` ausente ou falso, `max_tokens` fixo, as instruções do resumo em `system` e o texto na mensagem do usuário. O resumo SHALL aparecer na página como texto puro (nunca interpretado como HTML).

#### Scenario: Resumo de uma ata com CPF e e-mail
- **GIVEN** Ana e o Simulated
- **WHEN** ela cola uma ata com um CPF sintético e um e-mail de `example.com` e pede o resumo
- **THEN** o pedido ao Gateway usa `orbita-auto` sem streaming, e a página mostra o texto da resposta

#### Scenario: A PII aparece restaurada
- **GIVEN** o Simulated, que devolve na resposta os tokens que recebeu
- **WHEN** o texto enviado tem um CPF sintético
- **THEN** o resumo mostrado traz o CPF original, porque o Gateway mascarou na ida e restaurou na volta (o modelo nunca recebeu o CPF)

#### Scenario: Resposta com marcação HTML
- **WHEN** o resumo devolvido contém `<img src=x onerror=alert(1)>`
- **THEN** a página mostra o texto literal e não executa nada

### Requirement: Limites e validação do anexo no navegador
Atende às histórias 1 e 3. A página SHALL aceitar só `.txt`, `.md` e `.csv`, recusar arquivo maior que 200 KB (200 000 bytes) e recusar conteúdo binário (byte nulo ou caractere de substituição `U+FFFD` depois da leitura UTF-8), antes de chamar o Gateway, com uma mensagem em pt-BR. O texto colado SHALL ter o mesmo limite e a mesma recusa de conteúdo binário. O botão de resumir SHALL ficar desabilitado sem texto ou durante um pedido em andamento (sem pedido duplo).

#### Scenario: Arquivo grande
- **WHEN** a pessoa anexa um `.txt` de 250 KB
- **THEN** a página recusa com a mensagem do limite de 200 KB e nenhum pedido é enviado

#### Scenario: Extensão não suportada
- **WHEN** a pessoa anexa um `.pdf`, `.docx` ou `.png`
- **THEN** a página recusa e diz quais extensões aceita, sem enviar pedido

#### Scenario: Binário com extensão de texto
- **WHEN** a pessoa anexa um `.txt` com bytes binários
- **THEN** a página recusa como arquivo que não é texto, sem enviar pedido

#### Scenario: Clique duplo
- **WHEN** a pessoa clica em resumir duas vezes seguidas
- **THEN** só um pedido é enviado e o botão volta ao normal ao fim

### Requirement: Avisos do Gateway são mostrados
Atende à história 3. Quando a resposta trouxer `x-orbita-budget-warning` (`quota=85` ou `team_cap=92`) ou `x-orbita-route-warning`, a página SHALL mostrar o aviso em pt-BR junto do resumo, e SHALL mostrar o alias que atendeu (`x-orbita-route-alias`) e o `request_id`.

#### Scenario: Aviso de orçamento
- **WHEN** a resposta traz `x-orbita-budget-warning: team_cap=92`
- **THEN** a página mostra que o Teto da equipe chegou a 92% e o resumo continua visível

#### Scenario: Premium negado pelo Plano
- **WHEN** a resposta traz `x-orbita-route-warning`
- **THEN** a página avisa que o modelo mais simples foi usado por causa do Plano

### Requirement: Erros do Gateway viram mensagens legíveis
Atende à história 3. Para resposta que não seja `2xx`, a página SHALL mostrar uma mensagem em pt-BR escolhida por `error.code` (e, para código desconhecido, uma mensagem genérica) com o `request_id`, sem mostrar o corpo bruto nem JSON, e sem apagar o texto da pessoa. Para `429` com `retry-after`, a mensagem SHALL dizer quantos segundos esperar. Falha de rede SHALL virar "não foi possível falar com o Gateway".

#### Scenario: Orçamento esgotado
- **WHEN** o Gateway responde `429 budget_exceeded`
- **THEN** a mensagem diz que o limite do mês foi atingido, com o `request_id`, e o texto da pessoa continua na caixa

#### Scenario: Rate limit
- **WHEN** o Gateway responde `429 rate_limited` com `retry-after: 20`
- **THEN** a mensagem pede para tentar de novo em 20 segundos

#### Scenario: Texto grande demais para o modelo
- **WHEN** o Gateway responde `400 context_too_large`
- **THEN** a mensagem diz que o texto é grande demais e sugere resumir em partes

#### Scenario: Código desconhecido
- **WHEN** o Gateway responde `502` com um código que a página não conhece
- **THEN** a mensagem é genérica, com o `request_id`

#### Scenario: Gateway fora do ar
- **WHEN** a chamada falha na rede
- **THEN** a mensagem diz que não foi possível falar com o Gateway

### Requirement: O conteúdo da pessoa não é guardado nem registrado no navegador
Atende à história 5. A página SHALL NOT gravar o texto, o resumo nem o token em `localStorage`, `sessionStorage`, cookie ou `IndexedDB`, SHALL NOT enviar o conteúdo a outro destino que não o `POST /v1/messages` do mesmo origin e SHALL NOT escrever o conteúdo no console. O token SHALL ficar só em memória.

#### Scenario: Inspeção do código da página
- **WHEN** o teste lê `office.js` e `office-core.js`
- **THEN** não há uso de `localStorage`, `sessionStorage`, `document.cookie`, `indexedDB` nem `console.` com conteúdo

#### Scenario: Recarregar a página
- **WHEN** a pessoa recarrega a página
- **THEN** a caixa de texto, o resumo e o token estão vazios
