# Tasks

## 1. Base da solução (preparação, sem história própria)

- [x] 1.1 Criar a solução .NET com `Orbita.Gateway.Core`, `Orbita.Gateway.Data`, `Orbita.Providers.Simulated`, `Orbita.Gateway.Api` e os três projetos de teste, com `.gitignore` (inclui `.env` e `secrets.json`) e `.env.example` sem valores; verificar com `dotnet build` verde.
- [x] 1.2 Escrever o teste de arquitetura (NetArchTest) que falha se o `Core` referenciar Anthropic, OpenAI, EF Core, Npgsql ou `Orbita.Providers.*`; verificar que passa, e que falha ao adicionar uma referência proibida temporária.
- [x] 1.3 Criar `infra/docker-compose.yml` com `postgres` e o perfil `tests` (`dotnet test`), e registrar em `AGENTS.md` ("Comandos") o build e o teste; verificar que `docker compose --profile tests run tests` roda os testes vazios.

## 2. História 5: Tenants, Equipes com Teto, Planos e Usuários com seed

- [x] 2.1 Escrever `db/migrations/V001__roles.sql` (papéis `orbita_owner`, `orbita_app`, senha por placeholder do Flyway); verificar que rodar o Flyway duas vezes não reexecuta nada e que alterar uma migration já aplicada falha por checksum.
- [x] 2.2 Escrever `V002__tenancy.sql` com `tenants`, `teams` (Teto `NOT NULL CHECK > 0`), `plans` (Cota e aliases) e `users` com chaves compostas `(tenant_id, id)`; verificar com testes de banco que equipe sem Teto, Teto zero ou negativo, e usuário com equipe ou Plano de outro Tenant são recusados.
- [x] 2.3 Escrever o seed idempotente em `db/seed/` (fora de `db/migrations`, ativado só em desenvolvimento e testes) (`vertice`, `acme`, equipes com Teto, Planos básico e premium, Ana e Bruno com `sub` UUID fixo, domínio `example.com`); verificar com teste que aplicar duas vezes não duplica e que Ana e Bruno estão nos Tenants e Planos corretos.
- [x] 2.4 Adicionar o serviço `migrate` (imagem oficial do Flyway) ao compose, dependente do `postgres` saudável, com `db/migrations` e, em dev e testes, `db/seed`; verificar que `docker compose up migrate` termina com código 0 num banco vazio.
- [x] 2.5 Definir `IUserDirectory` no `Core` e implementá-la em `Data`, devolvendo Usuário, Equipe com Teto, Plano e aliases; verificar com testes de integração: Ana no `vertice` resolve, Bruno no `vertice` devolve ausência igual a um `sub` inexistente.

## 3. História 4: isolamento entre Tenants

- [x] 3.1 Escrever `V003__rls.sql`: `ENABLE` e `FORCE ROW LEVEL SECURITY` e políticas por `app.tenant_id` em `teams`, `plans` e `users`, política própria em `tenants`, `GRANT SELECT` ao `orbita_app`; verificar com teste de catálogo do banco que o papel da aplicação não é dono, superusuário nem `BYPASSRLS` e que o RLS está forçado em cada tabela.
- [x] 3.2 Implementar o `TenantScopedDbContextFactory` (transação do Pedido, `set_config(..., true)` antes de qualquer consulta) como único caminho de acesso; verificar com teste que conexão sem tenant devolve zero linhas e que conexão reaproveitada não enxerga o tenant anterior.
- [x] 3.3 Escrever os testes de banco de gravação cruzada (inserir linha de `acme` na sessão de `vertice` é recusado) e de `tenants` (só a linha do tenant da sessão).
- [x] 3.4 Escrever o teste genérico de isolamento que percorre os endpoints autenticados com Ana e Bruno; verificar que cobre `GET /v1/models` e `POST /v1/messages` e falha se um endpoint novo devolver dado do outro Tenant.

## 4. História 3: autenticação e identificação

- [x] 4.1 Configurar o JwtBearer (RS256, `iss`, `aud`, `exp`, `nbf`, tolerância configurável, chave pública ou `Authority`) e a leitura de `Authorization` e `x-api-key`; verificar com testes: token válido passa e os casos expirado, `nbf` futuro, `iss`, `aud`, chave errada, HS256 e `none` devolvem `401 unauthenticated`.
- [x] 4.2 Ler o `tenant_id` só do claim (nome configurável) e ignorar header, query e corpo; verificar com teste do header `x-tenant-id` forjado e do token sem tenant.
- [x] 4.3 Implementar o passo de resolução do Usuário e `403 user_not_provisioned`; verificar com testes: `sub` desconhecido, `sub` de outro Tenant (com resposta igual à do `sub` inexistente, exceto o `request_id`) e mudança de Plano refletida sem reemitir o token.
- [x] 4.4 Implementar a tabela `Auth:FrontByAzp` e o campo Frente no `TenantContext`; verificar com testes de `orbita-office`, `orbita-dev` e `claude-code` (Frente nula, pedido aceito).
- [x] 4.5 Implementar `/dev/token` só em `Development`, com a chave lida de `Auth:DevSigning:PrivateKeyPath` (volume do compose, gerada na primeira subida se não existir, e listada no `.gitignore`), e falha na inicialização fora de `Development` sem chave pública ou `Authority`; verificar com testes dos três cenários da spec e com um teste de que um token emitido continua válido depois de reiniciar o Gateway.
- [x] 4.6 Escrever a suíte de troca de emissor com dois emissores de teste (`iss`, `aud` e chaves diferentes); verificar que a mesma suíte passa nos dois sem mudar código.

## 5. História 6: núcleo agnóstico, catálogo e Simulated

- [x] 5.1 Implementar `CanonicalError` no `Core` e o `AnthropicErrorWriter` na borda (corpo com `type`, `error.type`, `error.code`, `request_id` e `x-orbita-error-code`); verificar com testes unitários do mapa de códigos e de integração do formato para `400`, `401`, `403` e `503`.
- [x] 5.2 Implementar `ICatalogStore`, `CatalogOptions` e a validação de inicialização (provedor sem adaptador, preço ou `MaxInputTokens` ausente, alias duplicado, "a preencher" só em desenvolvimento com aviso); verificar com testes unitários de cada falha e do aviso.
- [x] 5.3 Implementar o cálculo de custo no núcleo com os preços do catálogo; verificar com teste unitário do exemplo de 1.000 e 500 tokens, incluindo adaptador que devolve custo diferente.
- [x] 5.4 Implementar o adaptador Simulated determinístico com opções de erro, atraso, motivo `length` e uso em campos alternativos; verificar com testes unitários de mesma entrada e mesma saída e de cada opção.
- [x] 5.5 Implementar o `ChatClientFactory` por chave e o registro dos adaptadores no `Program.cs`; verificar que um alias apontando para provedor sem adaptador impede a inicialização.
- [x] 5.6 Escrever a suíte de integração parametrizada pelos catálogos `simulado-como-anthropic` e `simulado-como-openai`, mais o teste do Simulated com vocabulário diferente (`length` → `stop_reason: max_tokens`); verificar que a mesma suíte passa nos dois catálogos.
- [x] 5.7 Escrever o teste de que o Gateway não guarda estado (duas instâncias do `WebApplicationFactory` sobre o mesmo banco devolvem respostas equivalentes) e revisar o código para ausência de contador ou cache em memória.

## 6. Histórias 1 e 2: `/v1/messages` e `/v1/models`

- [x] 6.1 Implementar o pipeline em passos (`IPipelineStep`) e o contexto do pedido com `request_id`; verificar com teste unitário que os passos rodam em ordem e que um erro interrompe a sequência.
- [x] 6.2 Implementar o passo de streaming (`stream: true` → `400 streaming_not_supported` depois da resolução do Usuário e antes de alias e Plano); verificar com testes: alias inexistente com `stream: true`, e `401` sem token.
- [x] 6.3 Implementar os passos de alias e Plano (`400 unknown_model`, `403 alias_not_allowed`) sem chamar o Provedor; verificar com testes de Ana com `orbita-premium`, nome de modelo do provedor, e contagem zero de chamadas no Simulated.
- [x] 6.4 Implementar `POST /v1/messages` com o adaptador de entrada Anthropic (corpo → `ChatMessage`/`ChatOptions`, resposta → mensagem com `usage`, `stop_reason` e `x-orbita-request-id`); verificar com os testes de pedido simples, `request_id` distinto e Bruno com `orbita-premium`.
- [x] 6.5 Implementar `GET /v1/models` lendo o Plano do banco; verificar com testes de Ana, Bruno, isolamento entre Tenants e `401` sem token.

## 7. História 7: saúde, configuração e compose

- [x] 7.1 Implementar `/health/live` (sem banco) e `/health/ready` (consulta ao Postgres com o papel da aplicação, `503` sem detalhes); verificar com testes de banco no ar e fora do ar.
- [x] 7.2 Garantir a configuração por variáveis de ambiente (conexão, catálogo, `FrontByAzp`, autenticação) e escrever o teste de sobrescrita; verificar que nenhum segredo está no repositório.
- [x] 7.3 Adicionar o serviço `gateway` ao compose (depende de `migrate` concluído) e o `.env.example`; verificar que `docker compose up` sobe tudo e `/health/ready` devolve `200` sem chave de provedor.

## 8. Fechamento

- [x] 8.1 Rodar `openspec validate gateway-core-tenancy` e a suíte completa no perfil `tests`; verificar que as specs da change e o código não divergem (corrigir a spec com `/openspec-update-change` se divergirem).
- [x] 8.2 Atualizar o `AI-LOG.md` com o que foi pedido, o que a IA gerou e o que foi corrigido (inclusive erros da IA), e a seção "Comandos" do `AGENTS.md`; verificar que as duas entradas existem.
