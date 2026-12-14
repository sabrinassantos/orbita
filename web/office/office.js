// Órbita Office (Frente Office): rede e DOM. As regras puras ficam em office-core.js.
// Fala só com o Gateway do mesmo origin: /dev/token, /v1/messages e /v1/usage. Nada é guardado no navegador.
import {
  CLIENT_ID, USERS, MAX_BYTES, MSG_NO_GATEWAY, MSG_NO_METER, MSG_NO_ISSUER,
  validateFileMeta, validateText, buildRequest, budgetNotice, describeError, formatUsd, nearestLimit,
} from './office-core.js';

const byId = (id) => document.getElementById(id);
const ui = {
  user: byId('user'), file: byId('file'), text: byId('text'), button: byId('summarize'), size: byId('size'),
  error: byId('error'), notices: byId('notices'), summary: byId('summary'), info: byId('info'), meter: byId('meter'),
};

let token = null;
let busy = false;
let meterSequence = 0;

const showError = (message) => { ui.error.textContent = message ?? ''; };
const clearOutput = () => { ui.summary.textContent = ''; ui.notices.replaceChildren(); ui.info.textContent = ''; };
const refreshButton = () => { ui.button.disabled = busy || ui.text.value.trim() === ''; };
const showNotice = (message) => {
  const notice = document.createElement('div');
  notice.className = 'notice';
  notice.textContent = message;
  ui.notices.append(notice);
};

async function readFailure(response) {
  let code = null;
  let requestId = response.headers.get('x-orbita-request-id');
  try {
    const body = await response.json();
    code = body?.error?.code ?? null;
    requestId = body?.request_id ?? requestId;
  } catch { /* corpo sem JSON */ }
  return describeError({ status: response.status, code, requestId, retryAfter: response.headers.get('retry-after') });
}

async function ensureToken(force = false) {
  if (token && !force) return true;
  token = null;
  const user = USERS[ui.user.value];
  let response;
  try {
    response = await fetch('/dev/token', {
      method: 'POST', headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ sub: user.sub, tenant_id: user.tenant_id, client_id: CLIENT_ID }),
    });
  } catch { showError(MSG_NO_GATEWAY); return false; }
  if (response.status === 404) { showError(MSG_NO_ISSUER); return false; }
  if (!response.ok) { showError(await readFailure(response)); return false; }
  token = (await response.json()).access_token;
  return true;
}

const authHeader = () => ({ authorization: `Bearer ${token}` });

function meterRow(label, limit, isNearest) {
  const row = document.createElement('div');
  row.className = isNearest ? 'meter-row near' : 'meter-row';
  const name = document.createElement('span');
  name.textContent = label;
  const values = document.createElement('span');
  values.textContent = `${formatUsd(limit.spent_usd)} gasto, ${formatUsd(limit.reserved_usd)} reservado, `
    + `limite ${formatUsd(limit.limit_usd)}: ${limit.percent}%${isNearest ? ' (limite próximo)' : ''}`;
  row.append(name, values);
  return row;
}

async function fetchUsage() {
  if (!(await ensureToken())) return null;
  let response = await fetch('/v1/usage', { headers: authHeader() });
  if (response.status === 401 && await ensureToken(true)) response = await fetch('/v1/usage', { headers: authHeader() });
  return response.ok ? response.json() : null;
}

/** Só a consulta mais recente pinta o medidor, e só se o Usuário escolhido é o mesmo de quando ela começou. */
async function refreshMeter() {
  const requestedUser = ui.user.value;
  const sequence = ++meterSequence;
  let usage = null;
  try { usage = await fetchUsage(); } catch { /* cai em "indisponível" */ }
  if (sequence !== meterSequence || ui.user.value !== requestedUser) return;
  if (!usage) { ui.meter.textContent = MSG_NO_METER; return; }
  const period = document.createElement('div');
  period.className = 'muted';
  period.textContent = `Mês: ${usage.period.start.slice(0, 10)} a ${usage.period.end.slice(0, 10)} (UTC)`;
  const nearest = nearestLimit(usage);
  ui.meter.replaceChildren(period,
    meterRow('Cota', usage.quota, nearest === 'quota'),
    meterRow('Teto da equipe', usage.team_cap, nearest === 'team_cap'));
}

async function sendSummary(text) {
  try {
    return await fetch('/v1/messages', {
      method: 'POST', headers: { ...authHeader(), 'content-type': 'application/json' }, body: JSON.stringify(buildRequest(text)),
    });
  } catch { showError(MSG_NO_GATEWAY); return null; }
}

function showResult(response, body) {
  ui.summary.textContent = (body.content ?? []).filter((part) => part.type === 'text').map((part) => part.text).join('\n');
  const budget = budgetNotice(response.headers.get('x-orbita-budget-warning'));
  if (budget) showNotice(budget);
  if (response.headers.get('x-orbita-route-warning')) showNotice('O modelo mais simples foi usado por causa do seu Plano.');
  const requestId = body.request_id ?? response.headers.get('x-orbita-request-id') ?? 'n/d';
  ui.info.textContent = `Modelo: ${response.headers.get('x-orbita-route-alias') ?? 'n/d'}. Pedido ${requestId}.`;
}

async function summarize() {
  const text = ui.text.value;
  const invalid = validateText(text);
  if (invalid) { showError(invalid); return; }
  const requestedUser = ui.user.value;
  busy = true; ui.user.disabled = true; refreshButton(); showError(''); clearOutput();
  try {
    if (!(await ensureToken())) return;
    const response = await sendSummary(text);
    if (!response) return;
    if (!response.ok) {
      showError(await readFailure(response));
      if (response.status === 401) await ensureToken(true);
      return;
    }
    showResult(response, await response.json());
  } finally {
    busy = false; ui.user.disabled = false; refreshButton();
    if (ui.user.value === requestedUser) await refreshMeter();
  }
}

async function attachFile() {
  showError('');
  const file = ui.file.files[0];
  if (!file) return;
  const invalid = validateFileMeta(file.name, file.size);
  const content = invalid ? '' : await file.text();
  const unreadable = invalid ?? validateText(content);
  if (unreadable) { showError(unreadable); ui.file.value = ''; return; }
  ui.text.value = content;
  ui.text.dispatchEvent(new Event('input'));
}

function changeUser() {
  token = null; showError(''); clearOutput(); ui.meter.textContent = 'Carregando…';
  return refreshMeter();
}

ui.file.addEventListener('change', attachFile);
ui.text.addEventListener('input', () => {
  ui.size.textContent = `${new TextEncoder().encode(ui.text.value).length} de ${MAX_BYTES} bytes`;
  refreshButton();
});
ui.button.addEventListener('click', summarize);
ui.user.addEventListener('change', changeUser);

// Recarregar a página começa vazio, também em navegadores que restauram campos.
ui.text.value = ''; ui.file.value = ''; ui.user.value = 'ana';
refreshButton();
refreshMeter();
