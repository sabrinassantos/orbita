// Órbita Office: regras puras da página (sem DOM e sem rede). Quem usa é o office.js.

export const CLIENT_ID = 'orbita-office';
export const MODEL_ALIAS = 'orbita-auto';
export const MAX_BYTES = 200000;
export const MAX_TOKENS = 4096;
export const NEAR_LIMIT_PERCENT = 80;
export const EXTENSIONS = ['.txt', '.md', '.csv'];

// Usuários de teste do seed (só desenvolvimento).
export const USERS = {
  ana: { sub: 'a0000000-0000-4000-8000-000000000001', tenant_id: 'vertice' },
  bruno: { sub: 'b0000000-0000-4000-8000-000000000002', tenant_id: 'acme' },
};

export const MSG_NO_GATEWAY = 'Não foi possível falar com o Gateway.';
export const MSG_NO_METER = 'Consumo indisponível.';
export const MSG_NO_ISSUER = 'O emissor de token de desenvolvimento está indisponível neste ambiente.';

const SYSTEM = 'Você resume atas e documentos em português do Brasil. Seja fiel ao texto, não invente fatos, '
  + 'liste decisões e pendências quando houver e mantenha intactos os marcadores como [CPF_1] e [EMAIL_1].';

const ERROR_MESSAGES = {
  unauthenticated: 'Sua sessão expirou. Clique em Resumir de novo.',
  user_not_provisioned: 'Este usuário não está cadastrado no Tenant.',
  alias_not_allowed: 'O seu Plano não permite este modelo.',
  budget_exceeded: 'O limite de consumo do mês foi atingido (Cota ou Teto da equipe).',
  context_too_large: 'O texto é grande demais para o modelo. Resuma em partes menores.',
  invalid_request: 'O pedido não é válido.',
  unsupported_content: 'O conteúdo enviado não é suportado.',
  streaming_not_supported: 'Este modo de resposta não é suportado.',
  provider_error: 'O provedor do modelo falhou. Tente de novo em instantes.',
  provider_timeout: 'O provedor do modelo demorou demais. Tente de novo.',
  provider_rate_limited: 'O provedor do modelo está limitando pedidos. Tente de novo em instantes.',
  audit_unavailable: 'O serviço está indisponível no momento. Tente de novo.',
};
const GENERIC_ERROR = 'Não foi possível concluir o pedido.';

/** Valida um arquivo antes de ler. Devolve a mensagem de erro ou null. */
export function validateFileMeta(name, size) {
  const lower = String(name).toLowerCase();
  if (!EXTENSIONS.some((ext) => lower.endsWith(ext))) return 'Só aceito arquivos .txt, .md e .csv.';
  if (size > MAX_BYTES) return 'O arquivo passa de 200 KB.';
  return null;
}

/** Valida o texto (lido ou colado). Devolve a mensagem de erro ou null. */
export function validateText(text) {
  if (text.includes('\u0000') || text.includes('�')) return 'O texto não parece ser um texto legível.';
  if (new TextEncoder().encode(text).length > MAX_BYTES) return 'O texto passa de 200 KB.';
  return null;
}

export function buildRequest(text) {
  return { model: MODEL_ALIAS, max_tokens: MAX_TOKENS, system: SYSTEM, messages: [{ role: 'user', content: text }] };
}

/** Lê `x-orbita-budget-warning` (`quota=85` ou `team_cap=92`). Header ausente ou malformado devolve null. */
export function budgetNotice(header) {
  const match = /^(quota|team_cap)=(\d{1,3})$/.exec(header ?? '');
  if (!match) return null;
  const [, limit, percent] = match;
  const name = limit === 'quota' ? 'sua Cota' : 'o Teto da equipe';
  return `Atenção: ${name} chegou a ${percent}% do limite do mês.`;
}

/** `failure` traz `{ status, code, requestId, retryAfter }`, como o Gateway devolveu. */
export function describeError({ status, code, requestId, retryAfter }) {
  let message = ERROR_MESSAGES[code] ?? GENERIC_ERROR;
  if (status === 429 && code === 'rate_limited') {
    message = retryAfter
      ? `Muitos pedidos seguidos. Tente de novo em ${retryAfter} segundos.`
      : 'Muitos pedidos seguidos. Tente de novo em instantes.';
  }
  return requestId ? `${message} (pedido ${requestId})` : message;
}

export function formatUsd(value) { return `US$ ${Number(value).toFixed(4)}`; }

/** O limite de maior percentual, se chegou ao limiar de destaque; senão null. */
export function nearestLimit(usage) {
  const [name, limit] = [['quota', usage.quota], ['team_cap', usage.team_cap]]
    .reduce((best, current) => (current[1].percent > best[1].percent ? current : best));
  return limit.percent >= NEAR_LIMIT_PERCENT ? name : null;
}
