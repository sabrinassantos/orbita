# Roadmap de 12 meses

Linha do tempo visual em [roadmap-orbita.html](roadmap-orbita.html). A arquitetura está em [../arquitetura/arquitetura.md](../arquitetura/arquitetura.md). **Os prazos, os critérios e os números de time são hipóteses**; o primeiro piloto calibra os limites.

## Fases

| Fase | Período | Entra | Fica de fora |
|---|---|---|---|
| **0** | Semana 1 | O desafio: Gateway com testes e evals, protótipos Office e Dev, arquitetura e roadmap | Streaming, administração do Tenant, Keycloak real |
| **1** | Meses 1 a 3 | Piloto interno na Vértice. Keycloak real e painéis de custo em Grafana. Office e Dev em beta, com Claude Code funcionando (streaming e tool use). Evals no release. Criação de usuários pelo `tenant_admin`, com importação em lote. Idempotência. Auditoria com cópia externa e prova de adulteração. **LGPD:** RIPD, base legal, retenção e contrato com o provedor | Clientes externos, painel de administração, BYOK |
| **2** | Meses 4 a 6 | 3 a 5 clientes externos. Onboarding de Tenant, painel de administração, catálogo e planos no banco, BYOK, faturamento por uso, adaptador Foundry (hospedagem Azure), limite diário e criação de usuário no primeiro acesso para Tenants com SSO. **LGPD:** contrato por Tenant, exportar e apagar por Tenant, retenção configurável | Failover entre provedores, catálogo de agentes |
| **3** | Meses 7 a 9 | Caminho para 20 clientes: failover entre provedores, auditoria particionada e exportável, cache de orçamento, agentes publicáveis (ADR-003), roteamento por tipo de tarefa. SOC 2 em andamento | Formato OpenAI na entrada, residência de dados por região |
| **4** | Meses 10 a 12 | Produto vendável: precificação, SLA, entrada no formato OpenAI, residência de dados por Tenant e região, realm do Keycloak por Tenant | Fine-tuning, on-premises e marketplace público de agentes (fora do ano) |

## Critérios de passagem

| Passagem | Critério |
|---|---|
| 0 para 1 | Gateway com testes passando, evals rodados, protótipos demonstráveis, arquitetura e roadmap entregues |
| 1 para 2 | Uso recorrente no piloto (por exemplo, a maioria dos usuários ativa por 4 semanas seguidas), custo por usuário medido, Keycloak real, RIPD concluído, idempotência implementada e nenhum incidente de vazamento entre Tenants |
| 2 para 3 | 3 a 5 clientes externos em produção, onboarding sem intervenção manual, contrato de tratamento de dados com cada um e o primeiro SLA ou questionário de segurança respondido |
| 3 para 4 | Perto de 20 clientes, failover testado, auditoria exportável e SOC 2 em andamento |

## O que muda a ordem

- **Exigência de residência de dados antes da Fase 2:** antecipa o Foundry (hospedagem Azure) para a Fase 1.
- **Incidente de indisponibilidade:** antecipa o failover entre provedores (e, se preciso, o Bedrock) para a Fase 2.
- **Retries do cliente acima do esperado no piloto, ou faturamento por uso:** antecipa a idempotência.
- **Primeiro SLA, questionário de segurança ou SOC 2:** gatilho para contratar SRE ou segurança. A LGPD não é gatilho, porque vale desde o piloto.

## Trilhas por fase

| Fase | Arquitetura | Engenharia | Time |
|---|---|---|---|
| 1 | Keycloak real; OpenTelemetry e painéis de custo; auditoria com cópia externa; idempotência | CD com homologação e produção, revisão obrigatória, SLOs iniciais, evals no release | TL (cerca de 70% em código) e PO; o CI e os evals são o segundo revisor |
| 2 | Catálogo e planos no banco; BYOK; filtro de feature flags por Tenant e Plano; adaptador Foundry | Alertas e plantão, backup e restauração, rotação de segredos | 1º contratado: engenheiro sênior de plataforma. TL cai para cerca de 50% em código |
| 3 | Failover; auditoria particionada; cache de orçamento com reconciliação; agentes publicáveis | Testes de carga e de segurança, política de dívida técnica | Engenheiro de front/produto e de IA/qualidade (6 a 8 pessoas). TL cai para cerca de 30% |
| 4 | Realm por Tenant; residência de dados; formato OpenAI | SLA, recuperação de desastre, certificações | SRE ou segurança. TL cai para cerca de 20% |

Depois da Fase 2 o TL não aprova sozinho código dos caminhos críticos (orçamento, isolamento de Tenant e PII), e os ADRs passam por revisão externa antes de virarem decisão.
