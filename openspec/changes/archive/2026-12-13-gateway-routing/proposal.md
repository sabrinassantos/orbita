# Proposal

## Why

O desafio pede "uma regra simples de roteamento, como custo contra complexidade". Hoje o cliente sempre escolhe o **Alias de modelo** e o Gateway só valida. Esta change (2 de 8) adiciona a **Rota**: um alias especial `orbita-auto` pelo qual a Órbita escolhe entre `orbita-economico` e `orbita-premium` por uma regra determinística, com o motivo registrado, e a verificação de tamanho de entrada (`context_too_large`) antes de qualquer gasto. Sem isso, a demonstração de custo contra complexidade não existe e as changes de orçamento e auditoria não têm o alias final nem o motivo da Rota para usar.

## What Changes

- Alias especial `orbita-auto`: reservado do núcleo (não é entrada do Catálogo, não tem Provedor nem preço próprio), disponível para todo **Usuário** e listado em `GET /v1/models`. Resolve para um alias real do Catálogo.
- Regra da **Rota** (só sinais do próprio pedido): `orbita-premium` se houver `tools` ou se o prompt estimado passar de 2.000 tokens; caso contrário `orbita-economico`. Limite e alias de destino em configuração.
- Alias explícito continua valendo se o **Plano** permitir (senão `403 alias_not_allowed`); a Rota registra o motivo `alias_explicito`.
- Se a regra mandar para o premium e o Plano não permitir, usa o econômico, devolve `x-orbita-route-warning` e registra `premium_negado_por_plano`. Só o alias premium **explícito** recebe `403`.
- **Estimador de tokens único** no núcleo: caracteres do texto divididos por 3 (divisor em configuração), arredondado para cima. Serve a Rota e o `MaxInputTokens`; a change 3 o reutiliza na Reserva.
- `400 context_too_large` quando o prompt estimado passa do `MaxInputTokens` do alias final, antes de qualquer Reserva e sem chamar o Provedor.
- Headers de resposta `x-orbita-route-alias` e `x-orbita-route-reason` (só metadados) e a Rota no `RequestContext` para a auditoria da change 4.
- O mapeador da borda Anthropic passa a registrar a presença de `tools` no pedido canônico.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- Roteamento (seção inteira): regra determinística, `premium_negado_por_plano`, alias explícito, motivo da Rota, `context_too_large`, estimador único.
- Endpoints e erros: `400 context_too_large`, `403 alias_not_allowed`.
- Corte do prazo: "rota entre dois aliases".

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):** o `orbita-auto` como forma de pedir a rota automática, escolhido pela Sabrina em 13/12 (o doc não definia como o cliente pede a rota); os headers `x-orbita-route-alias` e `x-orbita-route-reason`; a precedência dos motivos (`uso_de_tools` antes de `prompt_longo`).

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Reserva, orçamento, `429`, `GET /v1/usage`, adaptador Anthropic | Change 3 (`gateway-budget`). |
| Mascaramento antes do estimador e linha de auditoria com a Rota | Change 4 (`gateway-audit-pii`). Aqui o estimador lê o texto como chega; a change 4 insere o mascaramento antes da Rota. |
| Encaminhar `tools` ao Provedor e devolver blocos `tool_use` | O MVA só aceita blocos de texto; `tools` serve de sinal para a Rota. Encaminhamento fica com o adaptador real (change 3) ou Fase 1. |
| Rota por tenant, por Frente, por tipo de tarefa ou classificador | Roadmap (Fases 2 e 3). Sem headers `x-orbita-frente` ou `x-orbita-task` no MVA. |
| Degradação de rota por orçamento | Ideia futura sem fase definida. |

## Histórias de usuário

1. **Como membro, quero pedir `orbita-auto` e deixar a Órbita escolher o modelo, para pagar o econômico em pedidos simples e o premium só quando precisar.**
   - Pedido curto, sem `tools`, vai para `orbita-economico`; prompt estimado acima de 2.000 tokens ou com `tools` vai para `orbita-premium`.
   - A resposta traz `x-orbita-route-alias` e `x-orbita-route-reason`; a mesma entrada sempre dá a mesma Rota.
2. **Como membro de Plano básico, quero que um pedido `orbita-auto` complexo funcione mesmo sem acesso ao premium, para não receber erro por uma escolha que não fiz.**
   - Rota calculada para o premium com Plano sem premium: `200` pelo econômico, `x-orbita-route-warning` e motivo `premium_negado_por_plano`.
   - Alias `orbita-premium` explícito no mesmo Plano continua `403 alias_not_allowed`.
3. **Como membro, quero escolher um alias explicitamente quando souber o que quero, para ter controle.**
   - Alias explícito permitido pelo Plano é respeitado, com motivo `alias_explicito`; `GET /v1/models` lista `orbita-auto` e os aliases do meu Plano.
4. **Como operação da Órbita, quero recusar cedo um prompt grande demais para o modelo, para não gastar orçamento nem chamar o Provedor à toa.**
   - Prompt estimado acima do `MaxInputTokens` do alias final devolve `400 context_too_large`, sem Provedor.
5. **Como desenvolvedor, quero um estimador de tokens único e determinístico no núcleo, para que Rota, limite de entrada e (depois) Reserva usem a mesma conta.**
   - Caracteres ÷ 3, arredondado para cima, divisor em configuração, coberto por teste unitário.

## Capabilities

### New Capabilities
- `request-routing`: alias `orbita-auto`, regra da Rota, motivo, aviso por Plano, estimador de tokens e `context_too_large`.

### Modified Capabilities
- `model-catalog`: `GET /v1/models` passa a listar também `orbita-auto`, para todo Usuário.

## Impact

- **Código:** `Orbita.Gateway.Core` (passo de Rota, estimador, opções, erro `context_too_large`), `Orbita.Gateway.Api` (mapeador lê `tools`, headers de rota, `/v1/models`, registro dos passos), `appsettings.json` (seção `Orbita:Routing`).
- **Testes:** unitários do estimador e da regra; integração com Ana e Bruno via Simulated; teste de isolamento de `GET /v1/models` atualizado.
- **Banco:** nenhuma migration; `orbita-auto` não entra no `allowed_aliases` do Plano.
- **Documentação:** `docs/decisoes-mva.md`, `GLOSSARY.md` (termo Rota) e `AI-LOG.md` ao fim.
- **Pontos em aberto:** ver "Open Questions" em `design.md`.
