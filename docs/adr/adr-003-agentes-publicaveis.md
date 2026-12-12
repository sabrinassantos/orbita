# ADR-003: Plataforma comum e agentes como unidade publicável

Identidade, **Tenants** e **Planos**, Gateway, observabilidade e **Evals** são compartilhados pelas três **Frentes**. Cada **Frente** só implementa o que é específico dela (interface, templates, contexto de repositório). Um **Agente** é a unidade que uma Frente publica, sempre chamando o Gateway.

## Considered Options

- **Três produtos independentes sobre o Gateway:** mais simples na primeira semana, mas duplica identidade, observabilidade e avaliação quando a plataforma passar de 1 para 20 **Tenants**.

## Consequences

- Nenhuma Frente chama um **Provedor** diretamente. Toda chamada de modelo passa pelo Gateway.
- O detalhe de como um Agente é descrito e publicado fica para a Fase 3 do roadmap; no MVA não há catálogo nem governança de Agentes: o protótipo Dev usa um agente definido por um arquivo simples (instruções e alias de modelo), e o Office usa o Gateway direto.
