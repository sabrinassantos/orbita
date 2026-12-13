# Tasks

## 0. Decisões e vocabulário (preparação)

- [x] 0.1 Registrar em `docs/decisoes-mva.md` ("Preparação para escalar", feature flags) os nomes `BudgetBlocking` e `SecretMasking`, o padrão ligado, a falha na inicialização e a semântica de cada flag; incluir **Feature flag** em `GLOSSARY.md`; verificar que os termos batem com as specs da change.

## 1. Histórias 4 e 1: costura e flags em configuração

- [x] 1.1 Criar `Orbita.Gateway.Core/Features` com `IFeatureFlags` e o enum `Feature`; verificar que o projeto `Core` compila sem novos pacotes.
- [x] 1.2 Adicionar o pacote `Microsoft.FeatureManagement` à `Orbita.Gateway.Api`, a seção `FeatureManagement` (as duas flags `true`) ao `appsettings.json` e `ConfigurationFeatureFlags` registrado em `ServiceRegistration`; valor fora do enum lança `ArgumentOutOfRangeException`; verificar com testes unitários: ligada, desligada, valor fora do enum e recarga da configuração sem cache próprio.
- [x] 1.3 Verificar com teste de integração que o padrão do repositório liga as duas flags e que `FeatureManagement__BudgetBlocking=false` e `FeatureManagement__SecretMasking=false` desligam só a flag correspondente.

## 2. História 3: falha cedo

- [x] 2.1 Estender o `StartupValidation` para exigir cada membro de `Feature` declarado com valor booleano (`bool.TryParse`) e listar as ausentes ou inválidas na exceção; registrar em log informativo `nome=valor`; verificar com testes de integração: flag removida e valor `talvez` impedem a inicialização com mensagem que cita o nome; flag extra é ignorada.

## 3. Histórias 2 e 4: arquitetura e não vazamento

- [x] 3.1 Acrescentar `Microsoft.FeatureManagement` à lista `Forbidden` do `CoreDependencyTests`; verificar que o teste passa e que falharia se o `Core` referenciasse o pacote.
- [x] 3.2 Verificar com teste de integração que `GET /v1/models` não traz header nem campo com estado de flag, e que o log de um pedido não contém o texto da mensagem.
- [x] 3.3 Provar com variável de ambiente real (`FeatureManagement__X=false`, coleção de testes sem paralelismo) que a variável vale sobre o `appsettings.json`.

## 4. Fechamento

- [x] 4.1 Rodar `docker compose --profile tests run --rm --build tests` e confirmar a suíte inteira verde; atualizar o `AI-LOG.md` (pedido, geração da IA, correções, erros da IA) e o `.env.example`/README se documentarem variáveis de ambiente.
- [x] 4.2 Corrigir o aviso `NU1903` fixando `Microsoft.Bcl.Cryptography` 10.0.16 na `Api` e criar o `Directory.Build.props` que transforma avisos de vulnerabilidade do NuGet em erro de build; verificar com `dotnet list package --vulnerable --include-transitive` sem achados.
