#!/usr/bin/env bash
set -euo pipefail

# Token: usa o SONAR_TOKEN do .env; sem ele, gera um com o admin padrão (instância local, só em 127.0.0.1).
if [ -z "${SONAR_TOKEN:-}" ]; then
  token_name="orbita-scan"
  auth="admin:${SONAR_ADMIN_PASSWORD:-admin}"
  curl -sf -u "$auth" -X POST "$SONAR_HOST_URL/api/user_tokens/revoke" -d "name=$token_name" >/dev/null || true
  SONAR_TOKEN=$(curl -sf -u "$auth" -X POST "$SONAR_HOST_URL/api/user_tokens/generate" -d "name=$token_name" \
    | sed -n 's/.*"token":"\([^"]*\)".*/\1/p') || true
  if [ -z "$SONAR_TOKEN" ]; then
    echo "Não consegui gerar o token com o admin padrão (a senha foi trocada?). Gere um em http://127.0.0.1:9100, Minha conta > Segurança, e defina SONAR_TOKEN no .env." >&2
    exit 1
  fi
fi

# Exceções (regra|arquivo). Só falso alarme ou decisão de projeto, cada uma com o motivo:
#  docker:S6471, docker:S6470  imagens só de desenvolvimento (tests e sonar): rodam como root e copiam o repositório (o .dockerignore exclui .env, .git e chaves)
#  csharpsquid:S1135           casa a palavra "todo" em português ("todo Usuário"); não há TODO no código
#  csharpsquid:S1144, S3459    classes de linha do BudgetLedger são preenchidas por reflexão (EF SqlQuery)
#  csharpsquid:S2094           CoreMarker é o marcador do assembly usado pelos testes de arquitetura
#  csharpsquid:S1118           `public partial class Program` é exigido pelo WebApplicationFactory
#  csharpsquid:S927            o parâmetro `options` da interface colidiria com o `options` do construtor primário
#  csharpsquid:S6667           o log do /health/ready grava só o tipo da exceção, de propósito (não vaza mensagem do banco)
rules=(
  "docker:S6471|infra/Dockerfile.tests"
  "docker:S6471|infra/Dockerfile.sonar"
  "docker:S6470|infra/Dockerfile.*"
  "csharpsquid:S1135|**"
  "csharpsquid:S1144|src/Orbita.Gateway.Data/Persistence/BudgetLedger.cs"
  "csharpsquid:S3459|src/Orbita.Gateway.Data/Persistence/BudgetLedger.cs"
  "csharpsquid:S2094|src/Orbita.Gateway.Core/CoreMarker.cs"
  "csharpsquid:S1118|src/Orbita.Gateway.Api/Program.cs"
  "csharpsquid:S927|src/Orbita.Gateway.Core/Providers/ResilientChatClient.cs"
  "csharpsquid:S927|src/Orbita.Providers.Simulated/SimulatedChatClient.cs"
  "csharpsquid:S6667|src/Orbita.Gateway.Api/Health/HealthEndpoints.cs"
)
ignore_args=()
keys=""
for i in "${!rules[@]}"; do
  keys+="${keys:+,}e$i"
  ignore_args+=("/d:sonar.issue.ignore.multicriteria.e$i.ruleKey=${rules[$i]%%|*}")
  ignore_args+=("/d:sonar.issue.ignore.multicriteria.e$i.resourceKey=${rules[$i]#*|}")
done

dotnet sonarscanner begin \
  /k:"orbita" /n:"Órbita" \
  /d:sonar.host.url="$SONAR_HOST_URL" \
  /d:sonar.token="$SONAR_TOKEN" \
  /d:sonar.cs.opencover.reportsPaths="**/TestResults/**/coverage.opencover.xml" \
  /d:sonar.exclusions="db/**,docs/**,web/**,.archify/**,**/bin/**,**/obj/**" \
  /d:sonar.issue.ignore.multicriteria="$keys" \
  "${ignore_args[@]}"

dotnet build Orbita.sln --no-incremental

# Teste falhando não impede o envio da análise; o código de saída dos testes é devolvido no fim.
tests_status=0
dotnet test Orbita.sln --no-build \
  --collect:"XPlat Code Coverage" \
  -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=opencover || tests_status=$?

dotnet sonarscanner end /d:sonar.token="$SONAR_TOKEN"

exit "$tests_status"
