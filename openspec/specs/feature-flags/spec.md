# feature-flags Specification

## Purpose

Define as **feature flags** do Gateway: a costura `IFeatureFlags` usada pelo núcleo, as duas flags do MVA (`BudgetBlocking` e `SecretMasking`), de onde vêm seus valores e como o Gateway se comporta quando uma flag está ausente. Atende às histórias 1 a 4 da proposta.

## Requirements

### Requirement: O núcleo consulta flags só por IFeatureFlags
Atende à história 4. O `Orbita.Gateway.Core` SHALL expor a interface `IFeatureFlags` com uma consulta assíncrona que recebe a flag como o enum `Feature` (membros `BudgetBlocking` e `SecretMasking`, cujos nomes são os nomes na configuração) e devolve verdadeiro ou falso. O `Core` SHALL NOT referenciar `Microsoft.FeatureManagement`; a implementação SHALL ficar na `Orbita.Gateway.Api`.

#### Scenario: Núcleo sem pacote de flags
- **WHEN** o teste de arquitetura inspeciona o `Core`
- **THEN** nenhuma dependência de `Microsoft.FeatureManagement` é encontrada

#### Scenario: Valor fora do enum
- **WHEN** o núcleo consulta com um valor que não é membro do enum `Feature` (cast inválido)
- **THEN** a consulta falha com erro de programação (`ArgumentOutOfRangeException`), em vez de devolver falso em silêncio

### Requirement: As flags vêm da configuração, ligadas por padrão
Atende às histórias 1 e 2. O Gateway SHALL ler as flags da seção `FeatureManagement` da configuração (arquivo e variáveis de ambiente, sendo a variável a que vale em caso de conflito) e o `appsettings.json` SHALL declarar `BudgetBlocking` e `SecretMasking` como `true`. A flag SHALL ser avaliada a cada consulta, sem guardar o valor em memória do Gateway além do que a própria configuração mantém.

#### Scenario: Padrão ligado
- **GIVEN** o Gateway iniciado com o `appsettings.json` do repositório
- **WHEN** o núcleo consulta `BudgetBlocking` e `SecretMasking`
- **THEN** as duas respostas são verdadeiras

#### Scenario: Valor alterado na configuração vale na consulta seguinte
- **GIVEN** `BudgetBlocking` verdadeira e uma fonte de configuração que sinaliza recarga
- **WHEN** o valor muda para `false` e a configuração é recarregada
- **THEN** a consulta seguinte devolve falso, sem o Gateway guardar o valor anterior

#### Scenario: Variável de ambiente desliga o bloqueio
- **GIVEN** `FeatureManagement__BudgetBlocking=false` no ambiente
- **WHEN** o núcleo consulta `BudgetBlocking`
- **THEN** a resposta é falsa e `SecretMasking` continua verdadeira

#### Scenario: Variável de ambiente desliga o mascaramento de segredos
- **GIVEN** `FeatureManagement__SecretMasking=false` no ambiente
- **WHEN** o núcleo consulta `SecretMasking`
- **THEN** a resposta é falsa e `BudgetBlocking` continua verdadeira

### Requirement: Flag conhecida ausente impede a inicialização
Atende à história 3. Na inicialização, o Gateway SHALL verificar que todo membro de `Feature` está declarado na configuração com valor booleano, e SHALL falhar ao subir, nomeando as flags ausentes ou inválidas, caso contrário.

#### Scenario: Flag removida da configuração
- **GIVEN** uma configuração sem `FeatureManagement:BudgetBlocking`
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha com mensagem que cita `BudgetBlocking`

#### Scenario: Valor que não é booleano
- **GIVEN** `FeatureManagement__SecretMasking=talvez`
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha com mensagem que cita `SecretMasking`

#### Scenario: Formato com filtros
- **GIVEN** `FeatureManagement:BudgetBlocking` declarada no formato de objeto (`EnabledFor`)
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha com mensagem que cita `BudgetBlocking` e diz que o formato com filtros não é suportado no MVA, sem chamá-la de "ausente"

#### Scenario: Flag desconhecida na configuração
- **GIVEN** uma flag extra `FeatureManagement:Experimental=true`
- **WHEN** o Gateway inicia
- **THEN** a inicialização segue e a flag extra é ignorada pelo núcleo

### Requirement: Flags não vazam para as respostas nem para os logs de conteúdo
O Gateway SHALL NOT incluir o estado das flags em respostas ao cliente e SHALL NOT registrar conteúdo de pedido ao avaliá-las. O log de inicialização MAY listar os nomes e valores das flags.

#### Scenario: Sem header de flag
- **WHEN** um pedido autenticado a `GET /v1/models` é respondido
- **THEN** nenhum header ou campo da resposta menciona flags
