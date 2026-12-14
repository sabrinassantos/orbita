# Órbita

Plataforma de IA com três **Frentes** (Gateway, Office, Dev). Hoje roda dentro da Vértice e deve virar produto vendido a outras empresas.

## Language

### Organização

**Tenant**:
Empresa que contrata a Órbita. Seus dados são isolados dos de outros **Tenants**. No MVA existem dois: `vertice` e `acme`.
_Avoid_: Cliente, customer, organização

**Aplicação cliente**:
Software que chama o Gateway em nome de um **Usuário** (Office, Dev, Claude Code).
_Avoid_: Cliente, client, consumidor

**Pedido**:
Cada uso da API do Gateway por uma **Aplicação cliente**, em nome de um **Usuário**. Todo **Pedido** autenticado de um **Tenant** gera uma linha na **Trilha de auditoria**.
_Avoid_: Requisição, request

**Frente**:
Uma das três linhas de produto da Órbita: Gateway, Office ou Dev.
_Avoid_: Módulo, produto

**Sem Frente**:
Estado de um **Pedido** cuja **Aplicação cliente** não pertence a nenhuma **Frente** (por exemplo, o SDK chamando o Gateway direto). É aceito, e aparece como Frente nula na **Trilha de auditoria** e como `sem_frente` nas métricas.
_Avoid_: Frente desconhecida, anônima

**Equipe**:
Grupo de **Usuários** dentro de um **Tenant**. Cada **Usuário** pertence a exatamente uma.
_Avoid_: Time, squad, departamento

**Usuário**:
Pessoa de um **Tenant** que usa a Órbita, pertencente a uma **Equipe** e com um **Plano**.
_Avoid_: Conta, account

### Modelos e roteamento

**Alias de modelo**:
Nome estável da Órbita (`orbita-economico`, `orbita-premium`) que as **Aplicações cliente** usam no lugar do nome do modelo no provedor.
_Avoid_: Modelo, nome do modelo

**Provedor**:
Empresa ou serviço que executa o modelo por trás de um **Alias de modelo** (Anthropic, OpenAI, Simulated).
_Avoid_: Vendor, fornecedor

**Catálogo**:
Lista de **Aliases de modelo** com provedor, modelo no provedor, preços e limite de entrada.
_Avoid_: Registro de modelos

**Rota**:
Escolha do **Alias de modelo** para um pedido, com o motivo registrado. O cliente pode pedir um alias explícito ou o alias reservado `orbita-auto`, que deixa a Órbita escolher entre `orbita-economico` e `orbita-premium`.
_Avoid_: Roteamento (para o resultado), decisão de modelo

### Orçamento

**Plano**:
Conjunto de **Cota** mensal e **Aliases de modelo** permitidos, atribuído a um **Usuário** (por exemplo, básico e premium).
_Avoid_: Assinatura, tier

**Cota**:
Limite mensal de gasto em USD de um **Usuário**, definido pelo seu **Plano**.
_Avoid_: Orçamento do usuário, limite

**Teto da equipe**:
Limite mensal obrigatório de gasto em USD de uma **Equipe**, somado ao consumo de todos os seus **Usuários**. É o orçamento por equipe que o desafio exige.
_Avoid_: Orçamento da equipe, pool

**Reserva**:
Valor estimado de um pedido separado da **Cota** e do **Teto da equipe** antes da chamada ao **Provedor**.
_Avoid_: Bloqueio de saldo, hold

**Reserva vigente**:
**Reserva** que ainda não venceu e, por isso, entra no cálculo do saldo disponível. Uma **Reserva** vencida é ignorada.
_Avoid_: Reserva ativa, reserva pendente

**Rate limit**:
Limite de **Pedidos** por **Usuário** nos últimos 60 segundos, igual para todos, contado no Postgres. Passar dele devolve `429 rate_limited` com `retry-after`. É vazão, não gasto: não se confunde com **Cota** nem com **Teto da equipe**.
_Avoid_: Throttling, quota de requisições

**Limite de pedidos simultâneos**:
Quantidade máxima de **Reservas vigentes** em aberto de um **Usuário** ao mesmo tempo. Passar dele devolve `429 concurrency_limit_exceeded`.
_Avoid_: Concorrência máxima, paralelismo

**Liquidação**:
Troca da **Reserva** pelo custo real depois da resposta, devolvendo a diferença.
_Avoid_: Acerto, fechamento

### Governança

**Trilha de auditoria**:
Registro imutável de cada pedido: quem, quando, **Alias de modelo**, **Provedor** e custo. Nunca guarda o conteúdo.
_Avoid_: Log, histórico

**Mascaramento**:
Troca de CPF, e-mail e segredos de código por tokens antes de o pedido chegar ao **Provedor**. O Gateway desfaz a troca na resposta.
_Avoid_: Anonimização, redação

**Ocorrência mascarada**:
Cada aparição de um CPF, e-mail ou segredo trocada por token no **Pedido**. A **Trilha de auditoria** guarda só a contagem por tipo, nunca o valor.
_Avoid_: Vazamento evitado, match

**Feature flag**:
Chave liga/desliga de um comportamento do Gateway, lida da configuração e consultada pelo núcleo por `IFeatureFlags`. No MVA há duas, ambas ligadas por padrão e iguais para todos os **Tenants**: `BudgetBlocking` (desligada, o estouro do limite só avisa, sem bloquear) e `SecretMasking` (desligada, só os segredos de código deixam de ser mascarados; CPF e e-mail seguem sempre mascarados).
_Avoid_: Toggle, flag de tenant, configuração

### Qualidade

**Eval**:
Avaliação da qualidade de respostas reais, nota dada por um modelo juiz com rubrica. Não substitui os testes automatizados.
_Avoid_: Teste de qualidade, benchmark

**Juiz**:
Modelo que dá a nota (1 a 5, com justificativa) de uma resposta de um **Eval**, comparando-a com a rubrica do caso. Usa sempre o outro **Alias de modelo** do avaliado e não é determinístico (os modelos Claude 5 recusam `temperature`).
_Avoid_: Avaliador, grader

**Gate dos evals**:
Condição para aprovar uma rodada de **Evals**: nota média geral de pelo menos 4, pelo menos 90% das execuções com nota 3 ou mais e **piso por caso** (nenhum caso com média abaixo de 3 nem com mais da metade das execuções abaixo de 3). Os limites são hipóteses a calibrar na Fase 1.
_Avoid_: Meta, threshold

**Agente**:
Unidade publicável de uma **Frente**, com instruções, ferramentas e **Alias de modelo** próprios.
_Avoid_: Bot, assistente
