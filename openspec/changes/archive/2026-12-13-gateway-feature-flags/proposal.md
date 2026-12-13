# Proposal

## Why

O orçamento (change `gateway-budget`) e o mascaramento de segredos (change `gateway-audit-pii`) precisam de chaves liga/desliga: o primeiro, para alternar entre **bloquear** e **só avisar** quando o limite estoura (útil para demonstrar o aviso sem travar a demonstração e para uma implantação gradual); o segundo, para manter o mascaramento de segredos atrás de uma flag, como decidido. Esta change (3 de 8) entrega a costura `IFeatureFlags` e as duas flags antes dessas duas changes, para que elas as consumam sem inventar mecanismo próprio. Fica deliberadamente simples (flags globais em configuração); o filtro por Tenant e Plano é o reforço da Fase 2 do roadmap.

## What Changes

- Costura `IFeatureFlags` no `Orbita.Gateway.Core` (sem pacote externo), com as flags como o enum `Feature` (o nome do membro é o nome na configuração).
- Implementação na `Orbita.Gateway.Api` sobre `Microsoft.FeatureManagement`, lendo a seção `FeatureManagement` da configuração (appsettings e variáveis de ambiente, 12-factor).
- Duas flags, ambas **ligadas por padrão** (comportamento seguro):
  - `BudgetBlocking`: ligada, o estouro do limite bloqueia (`429 budget_exceeded`); desligada, o pedido segue e só recebe o aviso.
  - `SecretMasking`: ligada, segredos de código são mascarados; desligada, só CPF e e-mail são mascarados.
- Validação na inicialização: as duas flags precisam estar declaradas na configuração; ausência impede o Gateway de subir (falha cedo, em vez de assumir "desligada" e abrir mão do bloqueio ou do mascaramento sem ninguém ter decidido isso).
- Auditoria de pacotes: `Microsoft.Bcl.Cryptography` fixado em 10.0.16 (vulnerabilidade transitiva do JwtBearer) e `Directory.Build.props` que transforma avisos de vulnerabilidade do NuGet em erro de build (acrescentado no apply).
- Teste de arquitetura: o `Core` continua sem `Microsoft.FeatureManagement`.
- Esta change **não** altera comportamento HTTP: orçamento e mascaramento ainda não existem. Ela entrega o mecanismo, a configuração e os testes da costura; as changes 3b e 4 passam a consultar as flags.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Preparação para escalar": `IFeatureFlags` entra no MVA; flags simples em configuração (Microsoft.FeatureManagement), só as duas acima, sem filtro por Tenant e Plano.
- Mascaramento: "o mascaramento de segredos fica atrás de feature flag".
- Ordem das changes: item 3, antes de `gateway-budget`.

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):** nomes `BudgetBlocking` e `SecretMasking`; padrão das duas ligado; falha na inicialização se uma flag conhecida não estiver declarada; avaliação a cada pedido, sem cache em memória.

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Consumir as flags (bloqueio de orçamento, mascaramento) | Changes 3b (`gateway-budget`) e 4 (`gateway-audit-pii`); aqui só o mecanismo. |
| Filtro por Tenant, Plano ou percentual | Fase 2 do roadmap; o MVA mostra o que foi deixado simples de propósito. |
| Flag do modo "mesmo formato" de mascaramento | Só nasce se o teste com o Claude Code falhar. |
| Alterar flags em tempo de execução (endpoint, painel, banco) | Fora do MVA (sem painel de administração); mudar flag = mudar variável de ambiente e reiniciar. |
| Flags de outros comportamentos (rate limit, rota) | Não decididas; não inventar. |

## Histórias de usuário

1. **Como operador da Órbita, quero ligar e desligar o bloqueio de orçamento por configuração, para demonstrar o aviso sem bloquear e liberar um Tenant de teste sem alterar código.**
   - O Gateway sobe com `FeatureManagement__BudgetBlocking=false` e `IFeatureFlags` devolve falso; sem a variável, devolve verdadeiro.
2. **Como operador, quero o mascaramento de segredos atrás de uma flag, para desligá-lo se ele gerar falso positivo em código legítimo, sem perder o mascaramento de CPF e e-mail.**
   - A flag é consultável pelo núcleo; o desligamento não afeta PII (regra aplicada na change 4).
3. **Como mantenedor, quero que o Gateway falhe ao subir se uma flag conhecida estiver ausente, para nunca rodar com o bloqueio ou o mascaramento desligado por esquecimento.**
4. **Como mantenedor, quero que o núcleo dependa só de `IFeatureFlags`, para trocar a implementação (Fase 2: filtro por Tenant e Plano) sem tocar nas regras.**

## Impact

- Novo: `Orbita.Gateway.Core/Features` (interface e constantes), `Orbita.Gateway.Api` (adaptador, pacote `Microsoft.FeatureManagement`, seção em `appsettings.json`, validação de inicialização).
- Testes: unitários, integração (inicialização com e sem flag; sobrescrita por variável de ambiente) e arquitetura.
- Sem migration, sem mudança de endpoint ou de erro.
