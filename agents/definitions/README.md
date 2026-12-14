# Agentes da Frente Dev

Um **Agente** é a unidade que uma Frente publica: instruções e **Alias de modelo** próprios, sempre chamando o Gateway (ADR-003). No MVA ele é um arquivo de texto simples. Não há registro, catálogo, versionamento nem permissões por Tenant: isso é a Fase 3 do roadmap.

## Formato

Um cabeçalho de linhas `chave: valor`, uma linha `---` e, depois dela, as instruções (texto livre, em Markdown).

| Campo | Obrigatório | O que é |
|---|---|---|
| `name` | não | Nome do agente (padrão: o nome do arquivo) |
| `model` | sim | Alias de modelo: `orbita-auto`, `orbita-economico` ou `orbita-premium` |
| `max_tokens` | não | Limite de saída, inteiro positivo (padrão 2000) |

Linhas em branco e linhas que começam com `#` no cabeçalho são ignoradas. Campo desconhecido ou repetido é recusado, com o nome do arquivo na mensagem.

O agente padrão (`code-review.md`) usa `orbita-auto`: um Usuário do Plano básico não pode pedir `orbita-premium` (`403 alias_not_allowed`), e a rota automática manda o pedido grande ao premium só para quem pode.

## Exemplo

```agent
name: revisor-curto
model: orbita-economico
max_tokens: 800
---
Revise o diff em português e liste, em no máximo três itens, os defeitos reais.
Se não houver defeito, diga isso. Não invente o que não está no diff.
```

Use com `orbita review --diff HEAD~1 --agent agents/definitions/meu-agente.md`.
