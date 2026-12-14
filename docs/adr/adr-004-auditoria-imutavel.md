# ADR-004: Trilha de auditoria imutável garantida pelo banco

- **Status:** Aceito para o MVA (revisão externa pendente)
- **Data:** 2026-12-12
- **Decisores:** Sabrina (Tech Lead)
- **Relacionados:** ADR-001 (Gateway agnóstico de provedor), ADR-002 (Isolamento multi-tenant)

A **Trilha de auditoria** registra uma linha por **Pedido**, com metadados e nunca com o conteúdo. Ela só vale se ninguém puder alterá-la depois, nem por engano da aplicação. No MVA, a imutabilidade é garantida pelo banco para a aplicação. Contra quem administra o banco, ela só passa a valer na Fase 1.

## Considered Options

- **Convenção na aplicação ("só insert no código"):** um bug ou uma migration descuidada altera ou apaga linhas, e nada no banco impede. Rejeitada.
- **Privilégios e gatilhos no banco (escolhida para o MVA):** o banco recusa a operação mesmo que a aplicação tenha um bug.
- **Cópia externa com bloqueio de escrita e prova de adulteração (Fase 1):** a única opção que vale contra superusuário e DBA, mas exige infraestrutura que o prazo de 1 semana não comporta.

## Decisão

1. **Dois papéis no banco.** O dono das tabelas roda só as migrations, nunca em runtime. O papel da aplicação não é dono: se fosse, poderia dar `GRANT` a si mesmo e desfazer o `REVOKE`.
2. **Privilégio mínimo.** O papel da aplicação tem só `INSERT` e `SELECT` na tabela de auditoria. `UPDATE`, `DELETE` e `TRUNCATE` são revogados (`TRUNCATE` é um privilégio separado de `DELETE` e não passa por RLS).
3. **Gatilhos como segunda barreira.** `BEFORE UPDATE OR DELETE` (por linha e por comando) e `BEFORE TRUNCATE` (por comando) levantam exceção. O gatilho por comando é necessário: com RLS forçado e sem política de `UPDATE` e `DELETE`, até o dono afeta zero linhas, e um gatilho só por linha nunca dispararia (o comando passaria em silêncio). O dono da tabela ainda consegue desabilitá-los, por isso o papel dono não é usado em runtime.
4. **RLS só com política de `SELECT` e `INSERT`.** Sem política para `UPDATE` e `DELETE`, o comando é negado. Isso fica explícito na migration e coberto por teste.
5. **Uma gravação, depois do desfecho, na mesma transação da Liquidação.** A tabela só aceita insert, então a linha não pode ser gravada antes e completada depois. A **Liquidação** e a linha de auditoria entram na mesma transação.
   - **Pedido bloqueado:** se o insert falhar, o pedido falha com `503` (falha fechada), porque o provedor nunca foi chamado.
   - **Pedido já atendido:** o Gateway tenta mais uma vez. Se persistir, devolve a resposta, a **Reserva** vence sozinha e libera o saldo, e o Gateway grava um registro de contingência no log estruturado (só metadados) e dispara um alerta. O custo desse pedido fica sem registro na trilha.
6. **Quais pedidos geram linha:** todo pedido autenticado com `tenant_id`, inclusive bloqueados e `400`. `team_id` e `user_id` são anuláveis. O `401` não é auditado (vira métrica e log).
7. **Testes.** Com o papel da aplicação, `UPDATE`, `DELETE` e `TRUNCATE` falham. Com o papel dono, o gatilho também bloqueia.

## Consequences

- **Limite declarado:** superusuário e DBA continuam podendo alterar a tabela, e o banco sozinho não detecta isso. A auditoria do MVA é imutável para a aplicação, não à prova de adulteração por quem administra o banco. O documento de arquitetura repete esse limite.
- **Fase 1:** cópia externa com bloqueio de escrita, fora do alcance de superusuário e DBA, e prova de adulteração por checkpoints periódicos assinados por lote. Não usamos uma cadeia de hash por linha, porque ela serializaria os inserts de cada tenant e conflitaria com a vazão e com a Reserva atômica.
- **Expurgo e LGPD:** "imutável" colide com exportar e apagar por tenant (Fase 2). A política de retenção da Fase 1 define um caminho privilegiado de expurgo, com papel próprio, separado dos papéis da aplicação e das migrations, e o próprio expurgo é registrado.
- **Disponibilidade e lacuna aceita:** uma indisponibilidade do banco de auditoria derruba os pedidos bloqueados (falha fechada), mas um pedido já atendido pelo provedor não é perdido: a lacuna na trilha é registrada no log de contingência, com alerta. Aceitamos, porque perder uma resposta já paga seria pior que ter uma lacuna rastreável.
