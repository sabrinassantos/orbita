# architecture-rules Specification

## ADDED Requirements

### Requirement: A CLI Dev fala com o Gateway só por HTTP e nada de `src/` depende dela
Atende às histórias 1 e 5. O projeto `Orbita.Dev.Cli` SHALL NOT referenciar `Orbita.Gateway.Core`, `Orbita.Gateway.Data`, `Orbita.Gateway.Api`, os adaptadores de provedor nem `Orbita.Evals`; e nenhum projeto de `src/` SHALL referenciar `Orbita.Dev.Cli`. Os testes SHALL poder referenciá-la.

#### Scenario: Referência indevida da CLI
- **WHEN** `Orbita.Dev.Cli.csproj` referencia `Orbita.Gateway.Core` ou `Orbita.Providers.Anthropic`
- **THEN** o teste de arquitetura falha e nomeia o projeto

#### Scenario: Referência indevida do Gateway
- **WHEN** `Orbita.Gateway.Api.csproj` referencia `Orbita.Dev.Cli`
- **THEN** o teste de arquitetura falha

#### Scenario: CLI limpa
- **WHEN** a CLI só tem o pacote `Anthropic` na versão dos demais projetos
- **THEN** o teste passa e a versão confere com a do adaptador (`SdkVersionTests`)
