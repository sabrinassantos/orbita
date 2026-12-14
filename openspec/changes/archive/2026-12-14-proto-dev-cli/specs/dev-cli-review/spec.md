# dev-cli-review Specification

## Purpose

Define o comando `orbita review`: ler o diff do repositório, anexar arquivos de texto como contexto, aplicar o Agente de revisão (definido por um arquivo simples, ADR-003) e imprimir a revisão devolvida pelo Gateway, sem streaming. Atende às histórias 1, 3 e 5 da proposta.

## ADDED Requirements

### Requirement: `orbita review` revisa o diff do repositório
Atende à história 1. `orbita review --diff <ref>` SHALL obter o diff com `git diff <ref>` no diretório atual (ou em `--repo <pasta>`), enviar ao Gateway uma única mensagem com o diff e imprimir o texto da revisão. A CLI SHALL usar as instruções e o Alias de modelo do Agente de revisão e um `max_tokens` finito.

#### Scenario: Revisão do último commit
- **GIVEN** um repositório com um commit que altera um arquivo
- **WHEN** o desenvolvedor roda `orbita review --diff HEAD~1`
- **THEN** o pedido ao Gateway contém o diff desse commit e as instruções do agente, e a revisão devolvida é impressa na saída padrão

#### Scenario: Sem alterações no diff
- **GIVEN** um `--diff` que não produz nenhuma linha
- **WHEN** o comando roda
- **THEN** a CLI informa que não há alterações para revisar, não chama o Gateway e sai com 1

#### Scenario: Referência inexistente
- **WHEN** o comando roda com `--diff` apontando para uma referência que o Git não conhece
- **THEN** a CLI mostra que o Git não encontrou a referência, não chama o Gateway e sai com 1

#### Scenario: Fora de um repositório
- **WHEN** o comando roda numa pasta que não é um repositório Git
- **THEN** a CLI informa isso, não chama o Gateway e sai com 1

#### Scenario: Pasta de `--repo` inexistente
- **WHEN** o comando roda com `--repo` apontando para uma pasta que não existe
- **THEN** a CLI nomeia a pasta, não chama o Git nem o Gateway e sai com 1

#### Scenario: Opção de outro comando
- **WHEN** `review` recebe `--json`, ou `usage` recebe `--diff`, `--context`, `--agent` ou `--repo`
- **THEN** a CLI recusa a opção, mostra o uso e sai com 1

#### Scenario: Sem `--diff`
- **WHEN** o comando roda sem `--diff`
- **THEN** a CLI mostra o uso do comando e sai com 1

### Requirement: Arquivos de contexto entram como texto
Atende à história 1. Cada `--context <arquivo>` (repetível) SHALL ser anexado ao pedido como texto, identificado pelo caminho, depois do diff. A CLI SHALL recusar, antes de qualquer chamada ao Gateway, arquivo inexistente, diretório e arquivo que não seja texto UTF-8 (binário), nomeando o arquivo, e SHALL sair com 1. A CLI SHALL informar quantos arquivos e quantos caracteres de contexto foram enviados.

#### Scenario: Dois arquivos de contexto
- **WHEN** o comando roda com `--context src/A.cs --context src/B.cs`
- **THEN** o pedido contém o diff, o conteúdo de `src/A.cs` e o de `src/B.cs`, cada um precedido do seu caminho

#### Scenario: Binário recusado
- **WHEN** um `--context` aponta para um arquivo com byte nulo ou UTF-8 inválido
- **THEN** a CLI recusa nomeando o arquivo, nenhum pedido chega ao Gateway e a saída é 1

#### Scenario: Arquivo inexistente
- **WHEN** um `--context` aponta para um caminho que não existe
- **THEN** a CLI recusa nomeando o caminho, nenhum pedido chega ao Gateway e a saída é 1

#### Scenario: Resumo do contexto
- **WHEN** a revisão é enviada com dois arquivos de contexto
- **THEN** a CLI informa "2 arquivos de contexto" e o total de caracteres enviados

### Requirement: O Agente de revisão é um arquivo simples
Atende à história 3. O agente SHALL ser definido por um arquivo de texto com cabeçalho `chave: valor` (`name`, `model`, `max_tokens`) e, depois de uma linha `---`, as instruções. O arquivo padrão SHALL ser `agents/definitions/code-review.md`, e `--agent <arquivo>` SHALL trocá-lo. A CLI SHALL recusar, nomeando o arquivo e o campo, um arquivo sem instruções, sem `model` ou com `max_tokens` que não seja inteiro positivo. Não SHALL haver registro, catálogo nem lista de agentes.

#### Scenario: Agente padrão
- **WHEN** `orbita review` roda sem `--agent`
- **THEN** o pedido usa o `model` e as instruções de `agents/definitions/code-review.md`

#### Scenario: Agente trocado
- **GIVEN** um arquivo de agente com outras instruções e `model: orbita-economico`
- **WHEN** o comando roda com `--agent` apontando para ele
- **THEN** o pedido usa esse alias e essas instruções

#### Scenario: Arquivo sem instruções
- **WHEN** o arquivo do agente não tem texto depois de `---`
- **THEN** a CLI recusa nomeando o arquivo, sem chamar o Gateway, e sai com 1

#### Scenario: Alias ausente
- **WHEN** o arquivo do agente não tem `model`
- **THEN** a CLI recusa nomeando o campo e sai com 1

### Requirement: O agente padrão usa a rota automática
Atende às histórias 3 e 5. O `model` do agente padrão SHALL ser `orbita-auto`, para a demonstração funcionar com Usuários de Planos diferentes: o Usuário do Plano básico não pode receber `403 alias_not_allowed` por um diff grande.

#### Scenario: Ana com um diff grande
- **GIVEN** Ana (Plano básico) e um diff acima do limite que a Rota manda ao premium
- **WHEN** ela roda `orbita review`
- **THEN** a revisão é entregue pelo econômico, sem `403`

### Requirement: A revisão é a resposta completa, sem streaming
Atende às histórias 1 e 5. A CLI SHALL pedir a resposta inteira e imprimi-la quando chegar. Se a resposta vier sem texto, a CLI SHALL informar isso e sair com 2. A revisão SHALL ir para a saída padrão e as mensagens da CLI (progresso, resumo do contexto, medidor) para a saída de erro, para a revisão poder ser redirecionada para um arquivo.

#### Scenario: Redirecionar a revisão
- **WHEN** o desenvolvedor roda `orbita review --diff HEAD~1 > revisao.md`
- **THEN** `revisao.md` contém só o texto da revisão

#### Scenario: Resposta sem texto
- **WHEN** o Gateway devolve `200` sem bloco de texto
- **THEN** a CLI informa que o modelo não devolveu texto e sai com 2

### Requirement: Segredos no diff são mascarados pelo Gateway, não pela CLI
Atende às histórias 1 e 5. A CLI SHALL enviar o diff como está e SHALL NOT implementar mascaramento próprio. O Gateway SHALL mascarar segredos e dados pessoais antes de chamar o Provedor (spec `pii-masking`), e a CLI SHALL imprimir a revisão como o Gateway a devolver.

#### Scenario: Chave no diff
- **GIVEN** um diff que adiciona uma linha com `password=abc12345` (valor sintético)
- **WHEN** a revisão roda contra o Gateway de teste com o Simulated
- **THEN** o texto que chegou ao Simulated traz `password=[PASSWORD_1]` e a CLI não alterou o diff antes de enviar
