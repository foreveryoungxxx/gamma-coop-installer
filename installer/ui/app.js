/* G.A.M.M.A. Coop - window UI front end. Renders the last snapshot, sends actions. No flow logic here. */
(function () {
'use strict';

const bridge = {
  send(a) { if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(a); else if (window.GCMock) window.GCMock.onAction(a); },
};
window.GC = { receive(msg) { if (msg.t === 'state') render(msg.s); else if (msg.t === 'browse') fillEdit(msg.path); } };
if (window.chrome && window.chrome.webview) window.chrome.webview.addEventListener('message', e => window.GC.receive(e.data));

const $ = (s, r) => (r || document).querySelector(s);
const esc = s => String(s == null ? '' : s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const T0 = performance.now();
const ph = p => 'animation-delay:-' + ((((performance.now() - T0) / 1000) % p)).toFixed(2) + 's';
const tc = t => 't-' + (t || 'text');
// text with [X] markup: escape first, then draw [Enter] / [U] / [5] as small keycaps
const ft = s => esc(s).replace(/\[([^\]\s][^\]]{0,10})\]/g, (m, k) => '<span class="kc in">' + k + '</span>');
const isPath = s => /^[A-Za-z]:\\/.test(s) || /^[A-Za-z]:\//.test(s);

let S = null;
let lastEditSeq = null;
let lastSelKey = '';
const scr = { t0: null, done: false };

/* ---------- small building blocks ---------- */
function tf(size, cls) {
  const p = (r, a) => (r * Math.cos(a * Math.PI / 180)).toFixed(2) + ',' + (-r * Math.sin(a * Math.PI / 180)).toFixed(2);
  let d = '';
  [90, 210, 330].forEach(c => {
    d += 'M' + p(100, c - 30) + ' A100 100 0 0 0 ' + p(100, c + 30) + ' L' + p(30, c + 30) + ' A30 30 0 0 1 ' + p(30, c - 30) + ' Z ';
  });
  const fast = cls && cls.indexOf('fast') >= 0;
  return '<span class="tf-wrap ' + (cls || '') + '" style="width:' + size + 'px;height:' + size + 'px"><svg viewBox="-100 -100 200 200" width="' + size + '" height="' + size + '" style="' + ph(fast ? 1.4 : 60) + '">' +
    '<circle class="ring" r="100" fill="none" stroke="#86e06c" stroke-width="1.5" vector-effect="non-scaling-stroke" style="' + ph(1.6) + '"/>' +
    '<g class="tf"><path d="' + d + '" fill="#86e06c"/><circle r="20" fill="#86e06c"/></g></svg></span>';
}
const KCL = { Enter: 'Enter', Esc: 'Esc', Del: 'Del', Up: '↑', Down: '↓', Left: '←', Right: '→', PageUp: 'PgUp', PageDown: 'PgDn' };
const kc = k => '<span class="kc">' + esc(KCL[k] || String(k).toUpperCase()) + '</span>';
const BETA = '<span class="beta" title="Установка с нуля ещё проверяется">бета</span>';
function btn(k, label, o) {
  o = o || {};
  return '<button class="btn' + (o.primary ? ' primary' : '') + (o.danger ? ' danger' : '') + (o.sm ? ' sm' : '') + '" data-act="key" data-k="' + esc(k) + '"' + (o.nav ? ' data-nav="1"' : '') + '>' + esc(label) + (k ? kc(k) : '') + '</button>';
}
function btns(keys) {
  const rank = k => (k.k === 'Esc' ? 0 : (k.primary ? 2 : 1));
  return (keys || []).map((k, i) => ({ k, i })).sort((a, b) => rank(a.k) - rank(b.k) || a.i - b.i).map(x => btn(x.k.k, x.k.label, x.k)).join('');
}
function icon(tone, glyph, cls) { return '<span class="ico ' + tc(tone) + ' ' + (cls || '') + '">' + glyph + '</span>'; }
const GL = { ok: '✓', fail: '✗', bad: '✗', warn: '!', skip: '–', done: '✓', pending: '·' };
function statusIco(st, big) {
  const tone = { ok: 'ok', done: 'ok', fail: 'bad', bad: 'bad', warn: 'warn', skip: 'dim', pending: 'dim' }[st] || 'dim';
  return icon(tone, GL[st] || '·', (big ? 'big ' : '') + (st === 'pending' ? 'pend' : ''));
}
function bar(f, cls) {
  if (f < 0) return '<div class="bar ind ' + (cls || '') + '"><i style="' + ph(3.2) + '"></i></div>';
  return '<div class="bar ' + (cls || '') + '"><i style="width:' + Math.round(Math.max(0, Math.min(1, f)) * 1000) / 10 + '%"></i></div>';
}
function lines(ls) {
  return (ls || []).map(l => l.t === '' ? '<div class="sp"></div>' : '<p class="p ' + tc(l.c) + (isPath(l.t) ? ' mono' : '') + '">' + ft(l.t) + '</p>').join('');
}
const panel = (head, body, extra) => '<section class="panel ' + (extra || '') + '">' + (head ? '<h3 class="ph">' + head + '</h3>' : '') + body + '</section>';
const callout = (tone, body, title, cls) => '<div class="callout ' + tc(tone) + ' ' + (cls || '') + '">' + (title ? '<div class="ct">' + esc(title) + '</div>' : '') + body + '</div>';
const chips = (arr, cls) => (arr || []).map(m => '<span class="mchip ' + (cls || '') + '">' + esc(m) + '</span>').join('');
const badge = (t, tone) => '<span class="badge ' + tc(tone || 'muted') + '">' + esc(t) + '</span>';
function pathbox(p, copy) { return '<div class="pathbox"><span class="grow">' + esc(p) + '</span>' + (copy ? '<span class="cp" data-act="copy" data-v="' + esc(p) + '" title="Скопировать">' + ICONS.copy + '</span>' : '') + '</div>'; }
const sw = (on, label, k, hint) => '<button class="sw ' + (on ? 'on' : 'off') + '" data-act="key" data-k="' + k + '"><i></i><span>' + esc(label) + '</span>' + (hint ? kc(hint) : '') + '</button>';
function wrapSvg(inner) { return '<svg viewBox="0 0 24 24" width="24" height="24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round">' + inner + '</svg>'; }
const ICONS = {
  install: wrapSvg('<path d="M12 3v11"/><path d="M7.5 10 12 14.5 16.5 10"/><path d="M4 15v4h16v-4"/>'),
  load: wrapSvg('<path d="M3 7h6l2 2h10v10H3z"/><path d="M12 11v6"/><path d="m9.5 14.5 2.5 2.5 2.5-2.5"/>'),
  save: wrapSvg('<path d="M5 3h11l3 3v15H5z"/><path d="M8 3v6h7V3"/><rect x="8" y="14" width="8" height="7"/>'),
  repair: wrapSvg('<path d="M14.5 6.5a4 4 0 0 0 5 5L11 20a2.1 2.1 0 0 1-3-3l8.5-8.5"/><path d="M14.5 6.5l3-3 3 3-3 3"/>'),
  integrity: wrapSvg('<path d="M12 3 5 6v6c0 4.5 3 7.5 7 9 4-1.5 7-4.5 7-9V6z"/><path d="m8.8 12.2 2.4 2.4 4-4.4"/>'),
  person: wrapSvg('<circle cx="12" cy="8.5" r="3.5"/><path d="M5 20c.8-4 3.8-6 7-6s6.2 2 7 6"/>'),
  copy: '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><rect x="8" y="8" width="12" height="12" rx="1"/><path d="M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3"/></svg>',
  warn: '<svg viewBox="0 0 24 24" width="30" height="30" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 3 2.5 20h19z"/><path d="M12 10v5"/><path d="M12 17.5v.5"/></svg>',
};
function hourglass(frac) {
  return '<svg class="hourglass" viewBox="0 0 60 80" width="60" height="80" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">' +
    '<path d="M10 6h40M10 74h40"/><path d="M14 6c0 18 12 24 16 34-4 10-16 16-16 34M46 6c0 18-12 24-16 34 4 10 16 16 16 34"/>' +
    '<path class="sand" style="' + ph(3) + '" d="M19 10h22c-2 10-8 14-11 20-3-6-9-10-11-20z" fill="currentColor" stroke="none" opacity=".55"/>' +
    '<path d="M30 40v26" stroke-dasharray="2 4" opacity=".7"/><path d="M20 72c3-6 7-9 10-9s7 3 10 9z" fill="currentColor" stroke="none" opacity="' + (0.25 + 0.5 * (frac || 0)).toFixed(2) + '"/></svg>';
}

/* ---------- navigation model ---------- */
const NAV = [
  { g: 'Игра', items: [
    { id: 'home', l: 'Главная' },
    { id: 'load', l: 'Загрузить сборку', kc: '2', menu: 1 },
    { id: 'save', l: 'Сохранить сборку', kc: '3', menu: 2 },
    { id: 'repair', l: 'Починить кооп', kc: '4', menu: 3 },
    { id: 'integrity', l: 'Проверить целостность', kc: '5', menu: 4 },
    { id: 'addmod', l: 'Добавить мод', kc: 'M', key: 'M' },
    { id: 'chars', l: 'Мои персонажи', kc: 'C', key: 'C' } ] },
  { g: 'Сообщество', items: [
    { id: 'team', l: 'Команда', kc: 'T', key: 'T' }, { id: 'achievements', l: 'Достижения', kc: 'A', key: 'A' } ] },
  { g: 'Журналы', items: [
    { id: 'shots', l: 'Скриншоты', kc: 'S', key: 'S' }, { id: 'logs', l: 'Логи', kc: 'J', key: 'J' }, { id: 'crashes', l: 'Вылеты', kc: 'L', key: 'L' } ] },
  { g: 'Настройки', items: [
    { id: 'settings', l: 'Общие', kc: 'N', key: 'N' }, { id: 'keys', l: 'Клавиши', kc: 'K', key: 'K' }, { id: 'gfx', l: 'Графика', kc: 'V', key: 'V' } ] },
  { g: 'Для хоста', items: [
    { id: 'helper', l: 'Моды для починки', kc: 'H', key: 'H' }, { id: 'base', l: 'Файл базы G.A.M.M.A.', kc: 'G', key: 'G' } ] },
  { g: 'Установка', items: [{ id: 'install', l: 'Установить с нуля', kc: '1', menu: 0, beta: true }] },
];
const KIND_NAV = {
  rootList: 'load', askRoot: 'load', buildList: 'load', diff: 'load', same: 'load', fullSync: 'load', closeGame: 'load', pending: 'load',
  profilePick: 'save', saved: 'save', integrity: 'integrity', extrasConfirm: 'integrity', repairOffer: 'repair', repairConfirm: 'repair',
  addModPick: 'addmod', addModChoose: 'addmod', addModConfirm: 'addmod', addModExists: 'addmod', addModFomod: 'addmod', addModDone: 'addmod',
  keys: 'keys', playProfile: 'home', gfx: 'gfx', crashes: 'crashes', shots: 'shots', chars: 'chars', logs: 'logs', settings: 'settings', moveCheck: 'settings', moveDone: 'settings', team: 'team', achievements: 'achievements', selfUpdate: 'settings', hostUpdate: 'settings', hostOffline: 'settings', rendererPick: 'settings', movePending: 'settings', repairHelper: 'helper', repairBuildConfirm: 'helper', repairDone: 'helper', basePlan: 'base', baseDone: 'base',
};
function navId(s) {
  if (s.nav) return s.nav;
  if (s.screen === 'install' || s.screen === 'progress') return s.screen === 'install' ? 'install' : null;
  if (s.page && s.page.kind === 'confirm') return (s.page.data && s.page.data.nav) || null;
  if (s.page) return KIND_NAV[s.page.kind] || null;
  return s.job ? null : 'home';
}
function playBlock(s) {
  const p = s.app.play || { profile: '', can: false, why: '' }, off = !p.can || s.locked;
  return '<div class="play"><div title="' + esc(p.can ? '' : p.why) + '"><button class="btn primary playbtn"' + (off ? ' disabled' : '') + ' data-act="key" data-k="F5"><svg viewBox="0 0 24 24" width="18" height="18"><path d="M7 4.5v15l12-7.5z" fill="currentColor"/></svg>Запустить G.A.M.M.A.' + kc('F5') + '</button></div>' +
    (p.can ? '' : '<div class="pl-why">' + esc(p.why) + '</div>') +
    (p.profile ? '<div class="pl-line"><span>профиль: «' + esc(p.profile) + '»</span><button class="lnk"' + (s.locked ? ' disabled' : '') + ' data-act="key" data-k="P" data-nav="1">сменить' + kc('P') + '</button></div>' : '') + '</div>';
}
function renderSide(s) {
  const on = navId(s);
  const ver = s.app.version + ' · G.A.M.M.A. ' + s.app.gamma + ' · xrRazom ' + s.app.xr;
  let h = '<div class="brand">' + tf(30, 'sm') + '<div><b>G.A.M.M.A. COOP</b><small>' + esc(ver) + '</small>' + (s.app.update ? '<button class="upchip" title="Вышла новая версия — обновить" data-act="key" data-k="U" data-nav="1">↑ ' + esc(s.app.update.latest) + '</button>' : '') + '</div></div>' + playBlock(s) + '<nav class="nav' + (s.locked ? ' locked' : '') + '">';
  NAV.forEach(g => {
    h += '<div class="ng">' + g.g + '</div>';
    g.items.forEach(it => {
      let attr = '';
      if (it.id === 'home') attr = s.page ? ' data-act="key" data-k="Esc" data-nav="1"' : '';
      else if (it.menu != null) attr = ' data-act="menu" data-i="' + it.menu + '"';
      else attr = ' data-act="key" data-k="' + it.key + '" data-nav="1"';
      h += '<button class="ni' + (on === it.id ? ' on' : '') + (it.beta ? ' wrapl' : '') + '"' + attr + '><span class="l">' + it.l + '</span>' + (it.beta ? BETA : '') + (it.kc ? kc(it.kc) : '') + '</button>';
    });
  });
  h += '</nav><div class="side-foot"><div class="lbl">Папка игры</div><div class="path mono" title="' + esc(s.app.root || '') + '">' + esc(s.app.root || 'не выбрана') + '</div>' +
    '<div class="orig" title="Оригинал: ' + esc(s.app.official) + ' · чужие копии — на свой риск">Оригинал: ' + esc(s.app.official) + ' · чужие копии — на свой риск</div></div>';
  return h;
}

/* ---------- screens ---------- */
const HUB = [
  { t: 'Установить G.A.M.M.A. с нуля', d: 'новая установка Anomaly, G.A.M.M.A. и кооп в пустую папку', ic: 'install' },
  { t: 'Загрузить сборку', d: 'найду файл сборки сам (Загрузки, LocalSend, рабочий стол) и покажу, что изменится', ic: 'load', wide: true },
  { t: 'Сохранить сборку', d: 'файл с твоими модами для друзей', ic: 'save' },
  { t: 'Починить кооп', d: 'поставить кооп заново из последней сборки (или применить файл починки от хоста)', ic: 'repair' },
  { t: 'Проверить целостность', d: 'сверю моды со списком файлов хоста: что пропало или изменилось, и что делать', ic: 'integrity' },
];
const HUB_ORDER = [1, 2, 3, 4, 0];
const HUB_ORDER_NOGAME = [0, 1, 2, 3, 4];
const TITLE = 'S.T.A.L.K.E.R. G.A.M.M.A. COOP';
function renderHome(s) {
  const a = s.app, st = (s.hub && s.hub.status) || {}, sel = s.hub ? s.hub.sel : 0;
  if (scr.t0 == null) { scr.t0 = performance.now(); startScramble(); }
  let h = '<div class="home"><div class="hero">' + tf(84) + '<div><h1 id="hero-title">' + esc(scr.done ? TITLE : scrambled(0)) + '</h1><div class="sub">G.A.M.M.A. Coop · установщик ' + esc(a.version) + ' · для G.A.M.M.A. ' + esc(a.gamma) + ' · xrRazom ' + esc(a.xr) + '</div></div></div>';
  let dl = '<dt>Папка</dt><dd class="mono">' + esc(a.root || 'не выбрана') + '</dd><dt>Сборка</dt><dd>' +
    (st.build ? '<span class="mono t-text">' + esc(st.build.id) + '</span> <span class="t-muted">· ' + esc(st.build.when) + ' · с ' + esc(st.build.source) + '</span>' : '<span class="t-muted">пока не загружена</span>') + '</dd>';
  if (a.play && a.play.profile) dl += '<dt>Профиль</dt><dd class="row"><span class="grow t-text">«' + esc(a.play.profile) + '»</span><button class="btn sm" data-act="key" data-k="P">Сменить' + kc('P') + '</button></dd>';
  if (a.radmin) dl += '<dt>Radmin VPN</dt><dd class="row">' + radminRow(a.radmin) + '</dd>';
  dl += '<dt>Команда</dt><dd class="row">' + teamRow(s.team) + '</dd>';
  if (st.sync) dl += '<dt>Состояние</dt><dd class="row ' + tc(st.sync.tone) + '"><span class="grow">' + ft(st.sync.text) + '</span><button class="btn sm" data-act="menu" data-i="4">Проверить' + kc('5') + '</button></dd>';
  h += panel('Твоя игра', '<dl class="stat">' + dl + '</dl>');
  const noGame = !!st.noGame;
  h += '<div class="cards">' + (noGame ? HUB_ORDER_NOGAME : HUB_ORDER).map((i, n) => {
    const c = HUB[i], hero = noGame && i === 0, wide = noGame ? hero : c.wide;
    return '<button class="acard' + (wide ? ' wide' : '') + (hero ? ' first' : '') + (sel === i ? ' sel' : '') + '" data-act="menu" data-i="' + i + '"><span class="ai">' + ICONS[c.ic] + '</span><span class="at">' + c.t + (i === 0 ? BETA : '') + kc(i + 1) + '</span><span class="ad">' + c.d + '</span></button>';
  }).join('') + '</div>';
  h += '<div class="useful"><span class="ul">Полезное</span><button class="btn sm" data-act="key" data-k="D">Аддоны Anomaly на ModDB ↗' + kc('D') + '</button></div></div>';
  return h;
}
function teamRow(t) {
  let txt, tone = 't-muted';
  if (!t) txt = 'узнаю…';
  else if (t.offline) txt = 'лаунчер не запущен';
  else if (t.role === 'host') {
    const on = (t.members || []).filter(m => m.online && m.state !== 'pending').length;
    if (t.team) { txt = esc(t.team) + ' · ' + on + ' онлайн'; tone = 't-ok'; } else txt = 'нет команды';
  } else {
    const me = t.me || {}, on = (me.roster || []).filter(m => m.online).length;
    if (me.state === 'member') { txt = esc(me.team || t.team) + ' · ' + on + ' онлайн'; tone = 't-ok'; }
    else if (me.state === 'searching' || me.state === 'pending') { txt = 'ждём ответа хоста'; tone = 't-warn'; }
    else txt = 'нет команды';
  }
  return '<span class="dot ' + tone + '"></span><span class="grow ' + tone + '">' + txt + '</span><button class="btn sm" data-act="key" data-k="T" data-nav="1">Открыть' + kc('T') + '</button>';
}
function radminRow(r) {
  if (r.state === 'on') return '<span class="dot t-ok"></span><span class="grow t-ok">запущен' + (r.ip ? ' · IP <span class="mono">' + esc(r.ip) + '</span>' : '') + '</span>' + (r.gui ? '' : '<button class="btn sm" data-act="key" data-k="W">Открыть' + kc('W') + '</button>');
  if (r.state === 'off') return '<span class="dot t-warn"></span><span class="grow t-warn">не запущен</span><button class="btn sm" data-act="key" data-k="W">Запустить Radmin' + kc('W') + '</button>';
  return '<span class="dot t-muted"></span><span class="grow t-muted">не установлен</span><button class="btn sm" data-act="key" data-k="W">Скачать Radmin VPN ↗' + kc('W') + '</button>';
}
const CH = '#%&*+=?@0123456789ABCDEF';
function scrambled(f) {
  let o = '';
  for (let i = 0; i < TITLE.length; i++) o += (TITLE[i] === ' ' || TITLE[i] === '.' || i < f * TITLE.length) ? TITLE[i] : CH[Math.floor(Math.random() * CH.length)];
  return o;
}
function startScramble() {
  const tm = setInterval(() => {
    const f = (performance.now() - scr.t0) / 1200, el = $('#hero-title');
    if (f >= 1) { scr.done = true; clearInterval(tm); }
    if (el) el.textContent = f >= 1 ? TITLE : scrambled(f);
  }, 40);
}

function renderJob(s) {
  const j = s.job;
  return '<div class="center"><div class="jobbox">' + panel('ЖДИ',
    '<div class="jt">' + tf(26, 'fast sm') + '<span>' + esc(j.title) + '</span></div><div class="barline">' + bar(j.pct, 'big') + (j.pct >= 0 ? '<span class="pct">' + Math.round(j.pct * 100) + '%</span>' : '') + '</div><div class="jl">' + esc(j.label || '') + '</div>') + '</div></div>';
}

function listHtml(items, sel, detail, o) {
  o = o || {};
  return '<div class="list">' + items.map((it, i) => '<div class="li' + (i === sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1"><div class="top">' + (o.fmt ? o.fmt(it, i) : '<span class="grow">' + esc(it) + '</span>') + '</div>' +
    (i === sel && detail && detail.length ? '<div class="more detail">' + detail.map(d => '<div class="' + (isPath(d) ? 'mono' : '') + '">' + esc(d) + '</div>').join('') + '</div>' : '') + '</div>').join('') + '</div>';
}
const toneBox = (p, tone) => callout(tone, lines(p.lines), '', 'big');

const INLINE = { saved: ['R'], diff: ['P', 'B'], keys: ['C', 'V'], settings: ['Enter', 'E', 'M', 'U', 'G', 'S', 'R', 'H', 'F'], team: ['E', 'R', 'X', 'W'], achievements: ['Del'], addModPick: ['O', 'D'] };
/* add a mod (part C) */
const AMEXT = { zip: 'ZIP', '7z': '7Z', rar: 'RAR' };
const amProf = (d, withBtn) => '<div class="amprof"><span class="t-muted">Мод встанет в профиль</span><b class="t-text">«' + esc(d.profile) + '»</b>' + (withBtn ? '<button class="btn sm" data-act="key" data-k="P">Сменить' + kc('P') + '</button>' : '') + '</div>';
const amKv = rows => '<dl class="kv">' + rows.filter(r => r).map(r => '<dt>' + r[0] + '</dt><dd>' + r[1] + '</dd>').join('') + '</dl>';
const KINDS = {
  rootList(p) {
    return '<div class="stack">' + lines(p.lines) + listHtml(p.items || [], p.sel, null, { fmt: it => '<span class="grow mono">' + esc(it) + '</span>' + (isPath(it) ? '' : '') }) + '</div>';
  },
  askRoot(p) { return '<div class="stack">' + callout('warn', lines(p.lines), '', 'big') + '</div>'; },
  buildList(p) {
    const d = p.data || {}, bl = d.builds || [];
    if (!bl.length) {
      return '<div class="stack">' + panel('', '<div class="empty">' + icon('warn', '!', 'big') + '<div class="mt">' + lines(p.lines) + '</div></div>') + '</div>';
    }
    let h = '<div class="stack"><div class="p t-text">' + esc(d.head || (bl.length === 1 ? 'Нашёл сборку:' : 'Нашёл сборки, новые сверху:')) + '</div><div class="list">';
    bl.forEach((b, i) => {
      h += '<div class="li' + (i === p.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1"><div class="top"><span class="when">' + esc(b.when) + '</span>' + badge('с ' + b.source) + badge('модов ' + b.mods.length) + badge(b.where) +
        (b.installed ? badge('уже стоит ✓', 'ok') : '') + '</div>' + (b.appNote ? '<div class="t-dim sm-t" style="margin-top:6px">' + esc(b.appNote) + '</div>' : '') +
        '<div class="more"><dl class="kv"><dt>Файл</dt><dd class="mono">' + esc(b.path) + '</dd><dt>Моды</dt><dd>' + chips(b.mods) + '</dd><dt>Сборка</dt><dd class="mono">id ' + esc(b.id || '(старый формат)') + ' · ' + esc(b.sizeMb) + ' МБ</dd></dl></div></div>';
    });
    return h + '</div></div>';
  },
  diff(p) {
    const d = p.data || {};
    const col = (t, g, tone, arr) => '<div class="dcol ' + tc(tone) + '"><h4><span>' + g + '</span>' + t + '<em>' + arr.length + '</em></h4>' + (arr.length ? '<ul>' + arr.map(x => '<li>' + esc(x) + '</li>').join('') + '</ul>' : '<div class="none">—</div>') + '</div>';
    const tag = (on, a, b) => '<span class="tag ' + (on ? 't-warn' : 't-dim') + '">' + (on ? a : b) + '</span>';
    let h = '<div class="stack"><div class="p t-text mono" style="margin:0">' + esc('Сборка от ' + d.from.when + ', с компьютера ' + (d.from.source || '?') + (d.from.id ? ', id ' + d.from.id : '')) + '</div>';
    h += '<div class="dcols">' + col('Добавить', '+', 'ok', d.add) + col('Обновить', '↻', 'accent', d.update) + col('Убрать — уйдут в резерв', '−', 'warn', d.remove) + col('Без изменений', '=', 'dim', d.keep) + '</div>';
    h += panel('Файлы игры', '<div class="row wrap" style="gap:22px"><span>bin ' + tag(d.bin, 'изменятся', 'как были') + '</span><span>gamedata ' + tag(d.gd, 'изменятся', 'как были') + '</span><span>список модов профиля ' + tag(true, 'заменится', '') + '</span></div>' +
      (d.cfgCount > 0 ? '<div class="p t-muted" style="margin-top:12px">Настройки модов хоста: ' + d.cfgCount + ' файлов (заменятся только отличающиеся)</div>' : ''));
    const g = d.gamma || {};
    if (g.same) h += '<div class="p t-ok">База G.A.M.M.A.: такая же, как у отправителя ✓</div>';
    else h += gammaBlock(g, 'У отправителя другая версия G.A.M.M.A.', false);
    h += panel('Параметры',
      '<div class="optrow"><div class="ol">Куда ставить</div><div class="seg"><button class="' + (d.coopProfile ? 'on' : '') + '" ' + (d.coopProfile ? '' : 'data-act="key" data-k="P"') + '>Кооп-профиль «GAMMA Coop»</button><button class="' + (d.coopProfile ? '' : 'on') + '" ' + (d.coopProfile ? 'data-act="key" data-k="P"' : '') + '>Основной профиль (как раньше)</button></div></div>' +
      '<div class="optnote t-muted">Отдельный список модов. Файлы модов, bin и настройки — общие для всех профилей.</div>' +
      (d.keys && d.keys.has ? '<div class="optrow"><div class="ol">Клавиши отправителя</div>' + sw(d.keys.take, d.keys.take ? 'Взять' : 'Не трогать', 'B', 'B') + '</div>' +
        (d.keys.take ? '<div class="optnote t-warn">Твои старые клавиши уйдут в резерв.</div>' : '') : ''));
    return h + '</div>';
  },
  same(p) {
    const d = p.data || {}, g = d.gamma || { same: true };
    return '<div class="stack"><div class="p t-text mono" style="margin:0">' + esc('Сборка от ' + d.from.when + ', с компьютера ' + (d.from.source || '?') + (d.from.id ? ', id ' + d.from.id : '')) + '</div>' +
      panel('', '<div class="big-ok">' + statusIco('ok', true) + '<div><h2 class="t-ok">Уже актуально — эта сборка уже применена.</h2><div class="t-text mt" style="margin-top:8px">Ничего менять не нужно. Если игра сломалась — в меню <span class="kc in">4</span> Починить кооп.</div></div></div>') +
      (g.same ? '' : gammaBlock(g, 'Но база G.A.M.M.A. другая, чем у отправителя', true)) + '</div>';
  },
  fullSync(p) {
    const ls = p.lines.filter(l => l.t !== '');
    return '<div class="stack">' + callout('warn', '<p class="p t-warn" style="font-size:16px">' + ft(ls[0].t) + '</p><p class="p t-text">' + ft((ls[1] || {}).t || '') + '</p>', 'Полная синхронизация', 'big') + '</div>';
  },
  closeGame(p) {
    return '<div class="center"><div class="jobbox">' + panel('', '<div class="row" style="gap:22px;align-items:flex-start"><span class="t-warn">' + ICONS.warn + '</span><div class="grow">' + lines(p.lines) +
      '<div class="pulse mt"><i></i>проверяю каждые 2 секунды…</div></div></div>') + '</div></div>';
  },
  profilePick(p) {
    return '<div class="stack">' + lines(p.lines) + listHtml(p.items, p.sel, null, { fmt: it => {
      const m = it.split('   ← ');
      return '<span class="grow">' + esc(m[0]) + '</span>' + (m[1] ? badge(m[1], 'accent') : '');
    } }) + '</div>';
  },
  saved(p) {
    const d = p.data || {}, warn = p.lines.filter(l => l.c === 'warn').pop();
    return '<div class="stack">' + panel('', '<div class="big-ok">' + statusIco('ok', true) + '<h2 class="t-ok">Файл сборки сохранён</h2></div>') +
      panel('Файл', pathbox(d.path, true) +
        (d.profile ? '<div class="row mt"><span class="grow t-text">Из профиля MO2: «' + esc(d.profile) + '»<span class="t-dim sm-t"> — сборка не изменится</span></span><button class="btn sm" data-act="key" data-k="R">Переименовать' + kc('R') + '</button></div>' : '') +
        '<div class="mt">' + badge('Размер ' + d.sizeMb + ' МБ') + ' ' + badge('файлов ' + d.files) + ' ' + '<span class="badge t-muted mono" style="text-transform:none;letter-spacing:0">id ' + esc(d.id) + '</span>' + (d.hasFiles ? ' ' + badge('список файлов модов есть ✓', 'ok') : '') + '</div>' +
        '<div class="ph mt2" style="margin-bottom:8px">Моды (' + d.mods.length + ')</div>' + chips(d.mods)) +
      (warn ? callout('warn', '<p>' + ft(warn.t) + '</p>', '', 'big') : '') + '</div>';
  },
  integrity(p) {
    const d = p.data || {};
    let h = '<div class="stack">';
    if (d.ok) {
      h += panel('', '<div class="big-ok">' + statusIco('ok', true) + '<div><h2 class="t-ok">Всё целое</h2><div class="t-text" style="margin-top:6px">Не нашёл ни пропавших, ни изменённых файлов</div></div></div><div class="mono t-muted mt">' + esc(d.stats + ' · ' + d.how) + '</div>') + (d.moved ? callout('ok', '<p>' + esc(d.moved) + '</p>', '', 'big') : '') +
        '<div class="p t-text">Это не значит, что игра точно не вылетит, но моды на месте и такие же, как у хоста.</div>';
    } else {
      h += panel('', '<div class="big-ok">' + statusIco('bad', true) + '<div><h2 class="t-bad">Найдены проблемы в модах: ' + d.bad.length + '</h2><div class="mono t-muted" style="margin-top:8px">' + esc(d.stats + ' · ' + d.how) + '</div></div></div>');
      if (d.moved) h += callout('ok', '<p>' + esc(d.moved) + '</p>', '', 'big');
      if (d.extras > 0) {
        h += callout('warn', '<p>Лишних файлов настроек: <b>' + d.extras + '</b> — из-за них xrRazom не пускает в игру. Кнопка «Убрать лишние файлы настроек» перенесёт их в GAMMA Coop\\removed_extras (не удаляя).</p>' +
          '<div class="mono t-text mt" style="font-size:12px">' + d.extraList.map(esc).join('<br>') + (d.extraMore > 0 ? '<br><span class="t-dim">…и ещё ' + d.extraMore + '</span>' : '') + '</div>', 'Лишние файлы настроек', 'big');
        if (!d.needHost) h += callout('ok', '<p>Хост не нужен: это чинится кнопкой «Убрать лишние файлы настроек» у тебя, потом я проверю моды ещё раз.</p>', '', 'big');
      }
      if (d.askHost) h += callout('warn', '<p>' + esc(d.askHost) + '</p>', '', 'big');
      if (d.copyPath) h += '<div><div class="ph">Файл для хоста:</div>' + pathbox(d.copyPath, true) + '</div>';
      else if (d.reportPath) h += '<div><div class="ph">Отчёт:</div>' + pathbox(d.reportPath, true) + '</div>';
      h += '<div class="list">' + d.bad.map(b => '<div class="li" style="cursor:default"><div class="top"><span class="grow t-text">' + esc(b.name) + '</span>' + badge(b.what, 'bad') + '</div>' + (b.example ? '<div class="mono t-muted" style="margin-top:6px;font-size:12px">напр. ' + esc(b.example) + '</div>' : '') + '</div>').join('') + '</div>';
    }
    return h + '</div>';
  },
  extrasConfirm(p) {
    const d = p.data || {};
    return '<div class="stack">' + panel('', lines(p.lines)) + '<div class="ph">Файлы (' + d.count + ')</div><div class="list">' +
      (d.list || []).map(x => '<div class="li" style="cursor:default"><span class="mono t-text" style="font-size:12px">' + esc(x) + '</span></div>').join('') + '</div>' +
      (d.more > 0 ? '<div class="t-dim sm-t">…и ещё ' + d.more + '</div>' : '') + '</div>';
  },
  keys: keysPage, gfx: gfxPage,
  crashes(p) {
    const rows = (p.items || []).map(it => { const m = /^(\d[\d.\-: ]*?)\s{2}(.*)$/.exec(it); return m ? [m[1], m[2]] : ['', it]; });
    return '<div class="stack">' + panel('', lines(p.lines)) + (rows.length ? '<div class="tblwrap"><table class="tbl"><thead><tr><th style="width:190px">Дата</th><th>Причина</th></tr></thead><tbody>' +
      rows.map((r, i) => '<tr class="rw' + (i === p.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1"><td class="mono">' + esc(r[0]) + '</td><td>' + esc(r[1]) + '</td></tr>').join('') + '</tbody></table></div>' : '') + '</div>';
  },
  shots(p) {
    const d = p.data || {}, fl = d.files || [];
    if (!fl.length) return '<div class="stack">' + panel('', '<div class="empty">' + icon('warn', '!', 'big') + '<div class="mt">' + lines(p.lines) + '</div></div>') + (d.dir ? '<div><div class="ph">Папка:</div>' + pathbox(d.dir, true) + '</div>' : '') + '</div>';
    return '<div class="shotsbox"><div class="sline"><span class="t-dim">Скриншотов: ' + fl.length + '</span><span class="grow mono t-muted sdir">' + esc(d.dir) + '</span></div><div class="sgrid">' + fl.map((f, i) =>
      '<div class="scard' + (i === p.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1" title="' + esc(f.name) + '"><div class="th">' +
      (f.img ? '<img loading="lazy" decoding="async" alt="" src="' + esc(f.src || (d.base + encodeURIComponent(f.name))) + '">' : '<div class="dds">DDS</div>') +
      '</div><div class="cap"><span class="cd">' + esc(f.when) + '</span><span class="cs">' + esc(f.size) + '</span></div></div>').join('') + '</div></div>';
  },
  chars(p) {
    const d = p.data || {}, cs = d.chars || [];
    let h = '<div class="stack"><div class="p t-muted sm-t chint">' + esc(d.hint) + '</div>' + (d.friend ? callout('warn', '<p>' + esc(d.friendHint) + '</p>', '', 'big') : '');
    if (d.state !== 'list') return h + panel('', '<div class="empty">' + icon(d.state === 'loading' ? 'dim' : 'warn', d.state === 'loading' ? '…' : '!', 'big') + '<div class="mt"><p class="p t-text">' + esc(d.msg) + '</p></div></div>') + (d.state === 'empty' && d.dir ? '<div><div class="ph">Папка:</div>' + pathbox(d.dir, true) + '</div>' : '') + '</div>';
    return h + '<div class="chlist">' + cs.map((c, i) => '<div class="ccard' + (i === p.sel ? ' sel' : '') + (c.open ? ' open' : '') + '"><div class="chead" data-act="selenter" data-i="' + i + '"><div class="cth">' +
      (c.thumb ? '<img alt="" decoding="async" src="' + esc(c.thumb) + '">' : '<div class="chph">' + ICONS.person + '</div>') + '</div><div class="cbody"><div class="cn">' + esc(c.name) + '</div><div class="cm"><span>' + esc(c.count) + '</span><span>последняя игра: ' + esc(c.last) + '</span></div>' +
      (c.partners ? '<div class="cpl">Играли вместе: <b>' + esc(c.partners) + '</b></div>' : '') + '</div><span class="chev">' + (c.open ? '▾' : '▸') + '</span></div>' +
      (c.open ? '<div class="csaves">' + (c.saves || []).map(x => '<div class="csv"><span class="ck">' + esc(x.kind) + '</span><span class="cw mono">' + esc(x.when) + '</span><span class="cpp">' + (x.partners ? esc(x.partners) : '') + '</span></div>').join('') + '</div>' : '') + '</div>').join('') + '</div></div>';
  },
  logs(p) {
    const d = p.data || {}, it = d.items || [], v = d.view;
    if (!it.length || !v) return '<div class="stack">' + panel('', '<div class="empty">' + icon('warn', '!', 'big') + '<div class="mt">' + lines(p.lines) + '</div></div>') + '</div>';
    return '<div class="logsbox"><div class="lglist">' + it.map((m, i) => '<div class="lgi' + (i === p.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1"><div class="r1"><span class="gchip">' + esc(m.group) + '</span><span class="nm">' + esc(m.name) + '</span></div><div class="r2">' + esc(m.when) + ' · ' + esc(m.size) + '</div></div>').join('') + '</div>' +
      '<div class="lgview"><div class="lgh"><div class="row"><span class="gchip">' + esc(v.group) + '</span><b class="lgn grow">' + esc(v.name) + '</b><span class="t-dim sm-t">' + esc(v.size) + '</span></div>' + pathbox(v.path, true) +
      (v.truncated ? '<div class="t-warn sm-t">последние 64 КБ — файл больше</div>' : '') + '</div><pre class="lgpre" id="logpre" data-name="' + esc(v.path) + '">' + esc(v.text) + '</pre></div></div>';
  },
  addModPick(p) {
    const d = p.data || {}, ar = d.archives || [];
    let h = '<div class="stack">' + amProf(d, true);
    if (ar.length) {
      h += '<div class="ph" style="margin:0">Новые архивы из «Загрузок»</div><div class="amgrid">' + ar.map((a, i) => '<div class="amcard' + (i === p.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1" title="' + esc(a.name) + '"><span class="amft ' + esc(a.ext) + '">' + esc(AMEXT[a.ext] || 'ARC') + '</span><div class="amb"><div class="amn">' + esc(a.name) + '</div><div class="amm">' + esc(a.size) + ' · ' + esc(a.when) + '</div></div></div>').join('') + '</div>';
    } else h += panel('', '<div class="empty">' + icon('warn', '!', 'big') + '<div class="mt"><p class="p t-text">В «Загрузках» нет архивов модов (.zip .7z .rar).</p><p class="p t-muted">Выбери файл или папку с модом сам или найди мод на ModDB.</p></div></div>');
    return h + '<div class="row wrap" style="gap:10px">' + btn('O', 'Выбрать файл…', {}) + btn('D', 'Найти на ModDB ↗', {}) + '</div></div>';
  },
  addModChoose(p) {
    const d = p.data || {}, rs = d.roots || [];
    return '<div class="stack">' + amProf(d, true) + '<div class="p t-text" style="margin:0">В архиве несколько вариантов — выбери нужный <span class="t-muted">(часто «Main» / «Base» сначала, патчи потом отдельно)</span></div>' +
      listHtml(rs, p.sel, null, { fmt: r => '<span class="grow mono">' + esc(r.rel) + '</span>' + badge('файлов ' + r.files) + badge(r.size) + (r.wrap ? badge('в gamedata', 'muted') : '') }) + '</div>';
  },
  addModConfirm(p) {
    const d = p.data || {};
    return '<div class="stack">' + amProf(d, true) + callout('accent', '<p>Мод встанет первым в списке — с самым высоким приоритетом: при конфликте файлов победят его файлы.</p>', '', 'big') +
      panel('Что сделаю', amKv([['Имя мода', '<b class="t-text">' + esc(d.name) + '</b> <button class="lnk" data-act="key" data-k="N">изменить' + kc('N') + '</button>'], ['Профиль', '«' + esc(d.profile) + '»'], [d.isDir ? 'Папка' : 'Архив', esc(d.archive)],
        ['Файлов', d.files + ' · ' + esc(d.size) + (d.wrap ? ' · положу в gamedata' : '')], ['Папка мода', '<span class="mono">' + esc(d.target) + '</span>']])) +
      (d.replace ? callout('warn', '<p>Старая папка этого мода уйдёт в резерв: <span class="mono">' + esc(d.backup) + '</span></p>', '', 'big') : '') + '</div>';
  },
  addModExists(p) {
    const d = p.data || {};
    return '<div class="stack">' + amProf(d, true) + callout('warn', '<p>Мод «' + esc(d.name) + '» уже стоит в этой игре:</p><p class="mono">' + esc(d.target) + '</p>', 'Такое имя занято', 'big') +
      panel('Что можно сделать', amKv([['Заменить', 'старая папка уйдёт в резерв: <span class="mono">' + esc(d.backup) + '</span>, на её место встанет новый мод'], ['Другое имя', 'поставлю рядом, под новым именем']])) + '</div>';
  },
  addModFomod(p) {
    const d = p.data || {};
    return '<div class="stack">' + amProf(d, false) + callout('warn', '<p>У мода свой установщик с выбором опций (FOMOD). Его ставит Mod Organizer: открой его → «Установить мод» (значок диска) → выбери этот архив.</p>', 'FOMOD', 'big') +
      '<div><div class="ph">' + (d.isDir ? 'Папка' : 'Архив') + '</div>' + pathbox(d.input, true) + '</div></div>';
  },
  addModDone(p) {
    const d = p.data || {};
    return '<div class="stack">' + panel('', '<div class="big-ok">' + statusIco('ok', true) + '<div><h2 class="t-ok">Мод «' + esc(d.name) + '» добавлен в профиль «' + esc(d.profile) + '»</h2><div class="t-muted" style="margin-top:6px">Он первый в списке — с самым высоким приоритетом</div></div></div>') +
      panel('Где лежит', amKv([['Папка мода', '<span class="mono">' + esc(d.target) + '</span>'], ['Файлов', d.files + ' · ' + esc(d.size)], d.modlistBackup ? ['Список модов', 'старый список сохранён: <span class="mono">' + esc(d.modlistBackup) + '</span>'] : null])) +
      (d.host ? callout('accent', '<p>Пересохрани сборку — друзья получат мод по сети при запуске. Кнопка «Сохранить сборку» внизу.</p>', '', 'big')
        : callout('warn', '<p>Если у хоста этого мода нет — у вас будет конфликт при игре вместе. Лучше пусть хост добавит мод у себя и пересохранит сборку.</p>', '', 'big')) + '</div>';
  },
  settings(p) {
    const scaleRow = d => { const v = d.uiScale; return '<div class="optrow"><div class="ol">Размер интерфейса</div><div class="grow"><div class="scl"><button class="btn sm" data-act="uiscale" data-v="' + Math.max(80, v - 10) + '" title="Меньше">−</button><input type="range" id="uiscale" min="80" max="150" step="10" value="' + v + '"><button class="btn sm" data-act="uiscale" data-v="' + Math.min(150, v + 10) + '" title="Больше">+</button><b class="t-text sv" id="uiscaleval">' + v + ' %</b><button class="btn sm" data-act="uiscale" data-v="100"' + (v === 100 ? ' disabled' : '') + '>Сбросить</button></div>' +
      '<div class="t-dim sm-t">Всё в окне становится крупнее или мельче. Ctrl + колесо мыши делает то же самое.' + (d.uiScalePending ? ' <span class="t-warn">Сохранится, когда будет папка игры.</span>' : '') + '</div></div></div>'; };
    const roleRow = d => !d.roleOk ? '<div class="optrow"><div class="ol">Роль этого ПК</div><div class="grow t-muted">Сначала установи игру</div></div>' :
      '<div class="optrow"><div class="ol">Роль этого ПК</div><div class="seg"><button class="' + (d.role === 'host' ? 'on' : '') + '" ' + (d.role === 'host' ? '' : 'data-act="key" data-k="H"') + '>Хост</button><button class="' + (d.role === 'friend' ? 'on' : '') + '" ' + (d.role === 'friend' ? '' : 'data-act="key" data-k="F"') + '>Друг</button></div>' + (d.role ? '' : '<span class="t-warn sm-t" style="margin-left:12px">не задана — определяется сама</span>') + '</div>' +
      '<div class="optnote t-muted">Хост раздаёт сборку и ведёт команду. Друг получает сборку от хоста. Лаунчер переключится в течение 30 секунд.</div>';
    const d = p.data || {};
    const row = (i, label, path) => '<div class="srow"><div class="sl">' + esc(label) + '</div><div class="spv mono" title="' + esc(path) + '">' + esc(path) + '</div><button class="btn sm" data-act="selenter" data-i="' + i + '">Открыть в проводнике</button></div>';
    return '<div class="stack">' +
      panel('Папки', '<div class="srows">' + row(0, 'Папка игры', d.root) + row(1, 'G.A.M.M.A. (Mod Organizer)', d.gamma) + row(2, 'Anomaly', d.anomaly) + '</div>') +
      panel('Команда', '<div class="row"><div class="grow"><div class="sl">Ник для команды</div><div class="nick">' + esc(d.nick) + '</div><div class="t-dim sm-t">Так тебя видят друзья в команде. До 32 символов.</div></div>' + btn('E', 'Изменить', { sm: true }) + '</div>') +
      panel('Запуск игры', '<div class="optrow"><div class="ol">Как стартует игра</div><div class="seg"><button class="' + (d.startMode === 'mo2' ? '' : 'on') + '" ' + (d.startMode === 'mo2' ? 'data-act="key" data-k="S"' : '') + '>Сразу в игру</button><button class="' + (d.startMode === 'mo2' ? 'on' : '') + '" ' + (d.startMode === 'mo2' ? '' : 'data-act="key" data-k="S"') + '>Открывать Mod Organizer</button></div>' + kc('S') + '</div>' +
        '<div class="optrow"><div class="ol">Рендер</div><div class="grow"><b class="t-text">' + esc(d.rendererLabel) + '</b><div class="t-dim sm-t">Каким запуском Anomaly открывать игру. Кнопка «Запустить» не меняется.</div></div>' + btn('R', 'Выбрать', { sm: true }) + '</div>') +
      panel('Роль этого ПК', roleRow(d)) +
      (d.uiScale != null ? panel('Интерфейс', scaleRow(d)) : '') +
      panel('Установщик', updRow(d.installer)) +
      panel('Переезд', '<p class="p t-text">Перенесу всю игру — Anomaly, G.A.M.M.A. и GAMMA Coop — в другую папку или на другой диск. Сначала проверю место, пути и запущенные программы и покажу, что сделаю. Ярлыки, ModOrganizer.ini и файлы кооп поправлю сам.</p>' +
        '<p class="p t-muted">На тот же диск игра переезжает мгновенно (папка просто переименуется). На другой диск копируется, проверяется, и только потом старая папка удаляется. Если что-то прервётся, при следующем запуске предложу закончить.</p><div class="mt">' + btn('M', 'Переехать…', {}) + '</div>') + '</div>';
  },
  moveCheck(p) {
    const d = p.data || {}, ls = d.lines || [];
    return '<div class="stack"><div class="g2"><div><div class="ph">Откуда</div>' + pathbox(d.from, true) + '</div><div><div class="ph">Куда</div>' + pathbox(d.to, true) + '</div></div>' +
      panel('Проверка', '<div class="checks mvl">' + ls.map(l => '<div class="chk ' + tc(l.tone === 'ok' ? 'text' : l.tone) + '">' + statusIco(l.tone) + '<span>' + esc(l.text) + '</span></div>').join('') + '</div>') +
      (d.canGo ? '<div class="p t-muted sm-t">Пока ничего не тронуто. «Переехать» начнёт переезд' + (d.mode === 'copy' ? ': игра скопируется и проверится, и только потом старая папка удалится.' : ': папка просто переименуется.') + '</div>'
        : callout('bad', '<p>Пока есть красные пункты, переезжать нельзя. Поправь их и проверь снова.</p>', '', 'big')) + '</div>';
  },
  moveDone(p) {
    const d = p.data || {};
    let h = '<div class="stack">' + panel('', '<div class="big-ok">' + statusIco('ok', true) + '<div><h2 class="t-ok">Игра переехала</h2><div class="t-muted" style="margin-top:6px">Теперь она лежит на новом месте</div></div></div>') +
      '<div class="g2"><div><div class="ph">Было</div>' + pathbox(d.from) + '</div><div><div class="ph">Стало</div>' + pathbox(d.to, true) + '</div></div>';
    h += panel('Что поправлено', '<div class="ph" style="margin-bottom:8px">Файлы с путями (' + (d.fixed || []).length + ')</div>' + ((d.fixed || []).length ? chips(d.fixed) : '<div class="t-muted">править было нечего</div>') +
      ((d.links || []).length ? '<div class="ph mt2" style="margin-bottom:8px">Ярлыки (' + d.links.length + ')</div>' + chips(d.links, 'ok') : '') +
      (d.mode === 'copy' ? '<div class="p ' + (d.oldDeleted ? 't-ok' : 't-warn') + ' mt">' + (d.oldDeleted ? 'Копия проверена, старая папка удалена.' : 'Старая папка осталась.') + '</div>' : ''));
    (d.warnings || []).forEach(w => { h += callout('warn', '<p>' + esc(w) + '</p>', '', 'big'); });
    h += panel('Windows Defender', '<div class="row"><div class="grow t-text">Добавлю в исключения новые папки игры (ANOMALY, GAMMA, GAMMA\\cache) и уберу старые.</div>' + btn('D', 'Обновить исключения', { sm: true }) + '</div>');
    return h + '</div>';
  },
  movePending(p) { return '<div class="stack">' + callout((p.data && p.data.confirm) ? 'bad' : 'warn', lines(p.lines), (p.data && p.data.confirm) ? 'Отменить переезд' : 'Переезд не закончен', 'big') + '</div>'; },
  playProfile(p) {
    const d = p.data || {}, pr = d.profiles || [];
    return '<div class="stack"><div class="p t-text" style="margin:0">' + esc((p.lines[0] || {}).t || '') + '</div>' + listHtml(pr.map(x => x.name), p.sel, null, { fmt: (n, i) => {
      const x = pr[i];
      return '<span class="grow">' + esc(x.name) + '</span>' + (x.play ? badge('сейчас для игры', 'accent') : '') + (x.mo2 ? badge('выбран в MO2', 'muted') : '') + (x.coop ? badge('кооп-профиль — сюда ставится сборка', 'ok') : '');
    } }) + '<div class="p t-muted sm-t">' + esc(d.note) + '</div></div>';
  },
  pending(p) { return '<div class="stack">' + callout('bad', lines(p.lines), 'Обновление не закончено', 'big') + '</div>'; },
  team: teamPage, achievements: achPage,
  confirm(p) { return '<div class="stack">' + callout('warn', lines(p.lines), 'Подтверди', 'big') + '</div>'; },
  selfUpdate(p) { const d = p.data || {}; return '<div class="stack">' + callout('accent', lines(p.lines), 'Обновление установщика', 'big') + panel('', amKv([['Сейчас', esc(d.current)], ['Вышла', '<b class="t-ok">' + esc(d.latest) + '</b>']])) + '</div>'; },
  hostUpdate(p) { const d = p.data || {}; return '<div class="stack">' + callout('accent', lines(p.lines), 'Обновление от хоста', 'big') + panel('', amKv([['У хоста', '<b class="t-ok mono">' + esc(d.host) + '</b>' + (d.created ? ' <span class="t-dim">от ' + esc(d.created) + (d.source ? ', ' + esc(d.source) : '') + '</span>' : '')], ['У тебя', '<span class="mono">' + esc(d.mine || 'нет') + '</span>'], ['Установщик', esc(d.app) + (d.hostApp ? ' <span class="t-dim">· у хоста ' + esc(d.hostApp) + '</span>' : '')]])) + '</div>'; },
  hostOffline(p) { const d = p.data || {}; return '<div class="stack">' + callout('warn', lines(p.lines), d.noaddr ? 'Адрес хоста неизвестен' : 'Хост не в сети', 'big') + '</div>'; },
  rendererPick(p) {
    const d = p.data || {};
    return '<div class="stack">' + lines(p.lines) + listHtml(p.items || [], p.sel, null, { fmt: (it, i) => '<span class="grow">' + esc(it) + '</span>' + ((i === 0 && !d.current) || (i > 0 && String(it).toLowerCase() === String(d.current || '').toLowerCase()) ? badge('сейчас', 'accent') : '') }) + '</div>';
  },
  error(p) { return '<div class="stack">' + callout('bad', lines(p.lines), '', 'big') + '</div>'; },
  info(p) { return '<div class="stack">' + callout('accent', lines(p.lines), '', 'big') + '</div>'; },
};
function updRow(u) {
  u = u || {};
  if (u.mode === 'friend') {
    const st = u.hostState, on = st === 'online', bad = st === 'offline' || st === 'noaddr';
    const note = on ? (u.same ? '<div class="t-ok sm-t">Сборка такая же, как у хоста ✓</div>' : '<div class="t-warn sm-t">У хоста другая сборка: <span class="mono">' + esc(u.host) + '</span>, у тебя <span class="mono">' + esc(u.mine || 'нет') + '</span></div>')
      : st === 'offline' ? '<div class="t-warn sm-t">Хост не в сети — пусть откроет GAMMA Coop. Нужен Radmin VPN у обоих.</div>'
      : st === 'noaddr' ? '<div class="t-warn sm-t">Адрес хоста неизвестен — вступи в его команду или загрузи его сборку.</div>' : '<div class="t-dim sm-t">Проверяю хост…</div>';
    return '<div class="row"><div class="grow"><div class="sl">Установщик</div><div class="nick">' + esc(u.current) + '</div><div class="t-dim sm-t">Сборка у тебя: <span class="mono">' + esc(u.mine || 'нет') + '</span></div>' + note + '</div>' +
      btn('U', on && !u.same ? 'Обновиться от хоста' : (bad ? 'Проверить снова' : 'Проверить хост'), { sm: true, primary: on && !u.same }) + btn('G', 'Обновить с GitHub', { sm: true }) + '</div>';
  }
  return '<div class="row"><div class="grow"><div class="sl">Установщик</div><div class="nick">' + esc(u.current) + '</div>' + (u.newer ? '<div class="t-ok sm-t">Вышла ' + esc(u.latest) + '</div>' : '<div class="t-dim sm-t">Версия берётся с GitHub.</div>') + '</div>' + btn('U', u.newer ? 'Обновить до ' + u.latest : 'Проверить обновления', { sm: true, primary: !!u.newer }) + '</div>';
}
const SEVS = { 1: ['bad', '1 · Критично — не сыграете вместе / вылет'], 2: ['warn', '2 · Серьёзно — возможен рассинхрон'], 3: ['accent', '3 · Заметно — разный звук и тексты'], 4: ['muted', '4 · Только у тебя — графика и интерфейс'] };
const sevChips = c => [0, 1, 2, 3].map(i => (c && c[i] > 0) ? '<span class="sevchip s' + (i + 1) + '" title="' + esc(SEVS[i + 1][1]) + '">' + c[i] + '</span>' : '').join('');
const STCOL = { idle: 'ok', mo2: 'warn', game: 'accent' };
// the second muted line under a nick: place · faction · HP (toned) · badge; '' when the member has no detail
function memberDetail(x) {
  if (!x) return '';
  const parts = [];
  if (x.place) parts.push(esc(x.place));
  if (x.faction) parts.push(esc(x.faction));
  if (x.hp != null && x.hp >= 0) parts.push('<span class="' + tc(x.tone || 'ok') + '">HP ' + x.hp + ' %</span>');
  const h = parts.join(' · ') + (x.invictus ? (parts.length ? ' ' : '') + '<span class="badge inv">Инвиктус</span>' : '');
  return h ? '<span class="md">' + h + '</span>' : '';
}
function teamMembers(d, p) {
  return '<div class="mlist">' + (d.members || []).map((m, i) => '<div class="mrow' + (i === p.sel ? ' sel' : '') + (m.pending ? ' pend' : '') + '" data-act="select" data-i="' + i + '"><span class="dot ' + (m.pending ? 't-warn' : (m.online ? 't-ok' : 't-dim')) + '"></span>' +
    '<span class="mn">' + esc(m.nick) + (m.isHost ? '<em>хост</em>' : '') + memberDetail(m.detail) + '</span><span class="ms ' + tc(m.pending ? 'warn' : (m.online ? STCOL[m.status] || 'ok' : 'dim')) + '">' + esc(m.statusText) + '</span>' +
    '<span class="mv mono">' + esc(m.app || '') + '</span><span class="mb mono">' + esc(m.build || '') + '</span><span class="mc">' + sevChips(m.counts) + '</span></div>').join('') + '</div>';
}
function teamConflicts(d, title) {
  const cs = d.conflicts || [];
  let h = '<div class="ph">' + esc(title) + '</div>';
  if (!cs.length) return h + '<div class="p t-ok">Конфликтов нет ✓</div>';
  for (let s = 1; s <= 4; s++) {
    const g = cs.filter(c => c.sev === s);
    if (!g.length) continue;
    h += '<div class="cgrp ' + tc(SEVS[s][0]) + '"><h4>' + esc(SEVS[s][1]) + '<em>' + g.length + '</em></h4>' + g.map(c => '<div class="citem"><div class="r1"><b class="t-text">' + esc(c.mod) + '</b><span class="badge">' + esc(c.kind) + '</span>' + (c.files ? '<span class="t-dim sm-t">' + c.files + ' файл.</span>' : '') + '<span class="grow"></span><span class="fx t-muted">' + esc(c.fixText || '') + '</span></div>' +
      (c.example ? '<div class="mono t-muted ex">' + esc(c.example) + '</div>' : '') + '</div>').join('') + '</div>';
  }
  if (d.conflictTotal > cs.length) h += '<div class="t-dim sm-t">…и ещё ' + (d.conflictTotal - cs.length) + '</div>';
  return h;
}
const NICKHINT = { xrrazom: ['как в xrRazom', 'dim'], windows: ['имя из Windows — лучше поставь свой', 'warn'] };
const nickRow = d => { const nh = NICKHINT[d.nickSource]; return '<div class="row"><span class="t-muted">Твой ник</span><span class="grow"><b class="t-text">' + esc(d.nick) + '</b>' + (nh ? '<span class="nhint sm-t ' + tc(nh[1]) + '">' + esc(nh[0]) + '</span>' : '') + '</span>' + btn('E', 'Изменить ник', { sm: true }) + '</div>'; };
function teamPage(p) {
  const d = p.data || {}, m = d.mode;
  if (m === 'loading') return '<div class="stack">' + panel('', '<div class="jt">' + tf(26, 'fast sm') + '<span>Подключаюсь к лаунчеру…</span></div>') + '</div>';
  if (m === 'offline') return '<div class="stack">' + callout('warn', '<p>' + esc(d.why) + '</p><p class="t-muted">Команда работает через сетевой процесс лаунчера. Он запускается сам, когда игра установлена.</p>', 'Лаунчер недоступен', 'big') + '</div>';
  let h = '<div class="stack">';
  if (m === 'hostNoTeam') h += callout('accent', '<p>Создай команду — друзья смогут вступить по коду приглашения и ты увидишь, чем их моды отличаются от твоей сборки.</p>', 'Команды пока нет', 'big') + panel('', nickRow(d));
  else if (m === 'host') {
    const codes = d.codes || [];
    h += panel('Команда', '<div class="row wrap"><h2 class="tname grow">' + esc(d.team) + '</h2>' + btn('R', 'Переименовать', { sm: true }) + btn('X', 'Распустить', { sm: true, danger: true }) + '</div>' +
      '<div class="ph mt2">Код приглашения</div>' + (codes.length ? '<div class="invite"><span class="code mono">' + esc(codes[0]) + '</span><span class="cp" data-act="copy" data-v="' + esc(codes[0]) + '" title="Скопировать">' + ICONS.copy + '</span></div>' : '<div class="t-warn">Не вижу ни одного сетевого адреса — запусти Radmin VPN.</div>') +
      '<div class="t-muted sm-t" style="margin-top:8px">Друзья вводят этот код у себя в «Команде». Нужен Radmin VPN.</div>' + (codes.length > 1 ? '<div class="sm-t t-dim mt">Другие адреса: ' + codes.slice(1).map(c => '<span class="mono">' + esc(c) + '</span>').join(', ') + '</div>' : '') + '<div class="mt">' + nickRow(d) + '</div>');
    h += panel('Участники (' + (d.members || []).length + ')', teamMembers(d, p));
    if ((d.members || []).length) h += panel('', teamConflicts(d, 'Конфликты: ' + (d.owner || '')));
  } else if (m === 'friendNone') {
    const st = (d.me || {}).state;
    h += callout(st === 'rejected' ? 'warn' : 'accent', '<p>' + (st === 'rejected' ? 'Хост отклонил заявку' : (st === 'noteam' ? 'У хоста нет команды — попроси его создать' : 'Введи код приглашения — Radmin-адрес хоста, и он увидит твою заявку.')) + '</p>', st === 'rejected' || st === 'noteam' ? '' : 'Ты пока не в команде', 'big') + panel('', nickRow(d));
  } else if (m === 'friendWait') h += panel('', '<div class="jt">' + tf(26, 'fast sm') + '<span>Ждём, пока хост примет заявку</span></div><div class="t-muted sm-t mt">Хост: <span class="mono">' + esc((d.me || {}).host) + '</span></div><div class="mt">' + nickRow(d) + '</div>');
  else if (m === 'friendLost') h += callout('warn', '<p>Хост недоступен — проверь, что у обоих запущен Radmin VPN.</p>', '', 'big') + panel('Radmin VPN', '<div class="row">' + (S.app.radmin ? radminRow(S.app.radmin) : '') + btn('W', 'Radmin', { sm: true }) + '</div>') + panel('', nickRow(d));
  else if (m === 'friendMember') {
    const me = d.me || {}, u = d.update || {};
    h += panel('Команда «' + esc(d.team) + '»', '<div class="t-muted">хост <b class="t-text">' + esc(me.hostNick || '') + '</b></div>' + teamMembers(d, p) + '<div class="mt">' + nickRow(d) + '</div>');
    if (u.state === 'running') h += panel('Обновление с хоста', '<div class="barline">' + bar(u.frac) + '<span class="pct">' + Math.round(u.frac * 100) + '%</span></div><div class="jl">' + esc(u.text) + '</div>');
    else if (u.state === 'error') h += callout('bad', '<p>' + esc(u.text) + '</p>', 'Обновление не вышло', 'big');
    h += panel('', me.checking ? '<div class="jt">' + tf(22, 'fast sm') + '<span>Проверяю моды…</span></div>' : (me.reported ? teamConflicts(d, 'Твои моды и сборка хоста') : '<div class="t-muted">Моды ещё не проверены</div>'));
  }
  return h + '</div>';
}
function achPage(p) {
  const d = p.data || {};
  if (d.mode === 'loading') return '<div class="stack">' + panel('', '<div class="jt">' + tf(26, 'fast sm') + '<span>Подключаюсь к лаунчеру…</span></div>') + '</div>';
  if (d.mode === 'offline') return '<div class="stack">' + callout('warn', '<p>' + esc(d.why) + '</p>', 'Лаунчер недоступен', 'big') + '</div>';
  let h = '<div class="stack">' + panel('', '<div class="row"><h2 class="grow">Открыто ' + d.done + ' из ' + d.total + '</h2></div><div class="barline mt">' + bar(d.total ? d.done / d.total : 0, 'big') + '</div>');
  const LOCK = '<svg viewBox="0 0 24 24" width="24" height="24" fill="none" stroke="#4f6747" stroke-width="2"><rect x="5" y="11" width="14" height="9" rx="1"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/></svg>';
  const card = i => {
    const hid = i.secret && !i.unlocked;
    const ico = !hid && /^ach\/[A-Za-z0-9_\-]+\.png$/.test(i.icon || '') ? '<img src="' + esc(i.icon) + '" alt="" draggable="false" onerror="this.remove()">' : '';
    return '<div class="acard' + (i.unlocked ? ' on' : ' off') + '"><div class="atop"><span class="aico' + (i.unlocked ? '' : ' lk') + '">' + (hid ? '<span class="aq">' + LOCK + '</span>' : '<span class="aph">' + tf(26) + '</span>') + ico + '</span><div class="atx"><div class="at2">' + esc(hid ? '???' : i.title) + '</div>' + (hid ? '' : '<div class="ad2">' + esc(i.desc) + '</div>') + '</div></div>' +
      (!hid && i.goal > 1 ? '<div class="barline">' + bar(i.value / i.goal, 'mini') + '<span class="pct sm-t">' + Math.round(i.value) + '/' + Math.round(i.goal) + '</span></div>' : '') + (i.unlocked ? '<div class="aw t-ok">открыто ' + esc(i.when) + '</div>' : '') + '</div>';
  };
  (d.groups || []).forEach(g => {
    const its = (d.items || []).filter(i => i.group === g.id && !i.secret);
    h += panel(esc(g.title) + '<span class="grow"></span><span class="t-dim">' + g.done + ' / ' + g.total + '</span>', '<div class="barline" style="margin-bottom:12px">' + bar(g.total ? g.done / g.total : 0, 'mini') + '</div><div class="agrid">' + its.map(card).join('') + '</div>');
  });
  const sec = (d.items || []).filter(i => i.secret), sc = d.secret || { done: 0, total: sec.length };
  if (sec.length) h += panel('Секретные<span class="grow"></span><span class="t-dim">открыто ' + sc.done + ' из ' + sc.total + '</span>', '<div class="barline" style="margin-bottom:12px">' + bar(sc.total ? sc.done / sc.total : 0, 'mini') + '</div><div class="agrid">' + sec.map(card).join('') + '</div>');
  return h + '<div class="areset">' + btn('Del', 'Сбросить прогресс', { sm: true, danger: true }) + '</div></div>';
}
function gammaBlock(g, head, same) {
  const names = (g.diff || []).join(', ');
  const ex = g.canUpdate
    ? (same ? '[U] обновит только отличающееся: репозитории с другой версией и моды, чей архив не совпадает со списком отправителя. Anomaly не качается.'
      : '[U] обновит только отличающееся: репозитории с другой версией и моды, чей архив не совпадает со списком отправителя. Anomaly и такие же моды не качаются. Потом применится сборка. Без [U] применю как есть — часть модов может не заработать.')
    : (same ? 'У тебя нет списка установленных модов (G.A.M.M.A. ставилась лаунчером), поэтому по частям не обновить. [U] — полная синхронизация базы G.A.M.M.A. (~32 ГБ, с подтверждением).'
      : 'У тебя нет списка установленных модов (G.A.M.M.A. ставилась лаунчером), поэтому по частям не обновить. [U] — полная синхронизация базы G.A.M.M.A. (~32 ГБ, с подтверждением). Без [U] применю только сборку — часть модов может не заработать.');
  return callout('warn', '<p class="t-warn">' + esc(head) + ' (' + esc(names) + ')</p>' + (g.hint ? '<p class="' + (/GitHub/.test(g.hint) ? 't-warn' : 't-muted') + '">' + esc(g.hint) + '</p>' : '') + '<p class="t-text sm-t">' + ft(ex) + '</p>', '', 'big');
}
function keysPage(p) {
  const d = p.data || {}, rows = d.rows || [];
  const cl = d.conflicts > 0 ? 'bad' : (d.possible > 0 ? 'warn' : 'ok');
  let h = '<div class="keysbox"><div class="toolbar"><button class="toggle' + (d.onlyConf ? ' on' : '') + '" data-act="key" data-k="C">Только конфликты' + kc('C') + '</button><button class="toggle' + (d.showAll ? ' on' : '') + '" data-act="key" data-k="V">Все MCM' + kc('V') + '</button>' +
    '<span class="' + tc(cl) + ' sm-t" style="margin-left:6px">' + esc(d.onlyConf ? 'Показаны только конфликты' : 'Конфликтов: ' + d.conflicts + ' (точно) + ' + d.possible + ' (возможно)') + '</span>' + (d.changed > 0 ? '<span class="badge t-ok" style="margin-left:auto">не сохранено: ' + d.changed + '</span>' : '') + '</div>';
  h += '<div class="tblwrap"><table class="tbl"><thead><tr><th>Действие</th><th style="width:170px">Моя</th>' + (d.hasHost ? '<th style="width:170px">У хоста</th>' : '') + '<th style="width:40px">!</th></tr></thead><tbody>';
  if (!rows.length) h += '<tr><td colspan="4" class="' + (d.onlyConf ? 't-ok' : 't-warn') + '" style="padding:22px 14px">' + (d.onlyConf ? 'Конфликтов нет ✓' : 'Клавиш не нашёл') + '</td></tr>';
  rows.forEach((r, i) => {
    if (r.header) { h += '<tr class="gh"><td colspan="4">' + esc(r.name) + '</td></tr>'; return; }
    h += '<tr class="rw' + (i === d.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '" data-dbl="1"><td>' + esc(r.name) + '</td><td class="kcell ' + (r.changed ? 't-ok' : '') + '">' + esc(r.mine) + (r.changed ? ' •' : '') + '</td>' +
      (d.hasHost ? '<td class="kcell ' + (r.hostDiff ? 't-warn' : 't-dim') + '">' + esc(r.host || '') + '</td>' : '') + '<td>' + (r.flag === '!' ? '<span class="flag bad">!</span>' : (r.flag === '?' ? '<span class="flag warn">?</span>' : '')) + '</td></tr>';
  });
  h += '</tbody></table></div>';
  const s = rows[d.sel];
  if (s && !s.header) h += '<div class="dline ' + (s.flag === '!' ? 't-bad' : (s.flag === '?' ? 't-warn' : 't-muted')) + '">' + ft(s.note || (s.mcm ? 'MCM: ' + s.id : 'Действие: ' + s.id + ' · Shift+Enter или [2] — вторая клавиша')) + '</div>';
  if (d.note) h += '<div class="dline t-warn">' + ft(d.note) + '</div>';
  else h += '<div class="dline t-dim">' + esc(!d.hasHost ? 'Клавиши хоста появятся, когда здесь будет файл сборки от хоста' : (d.hostFrom ? 'Клавиши хоста: ' + d.hostFrom : '')) + '</div>';
  return h + '</div>';
}
function gfxPage(p) {
  const d = p.data || {}, rows = d.rows || [];
  let h = '<div class="stack">' + panel('Железо', '<div class="hw"><div class="it t-text">' + esc(d.hw1) + '</div><div class="it t-muted">' + esc(d.hw2) + '</div></div>');
  h += panel('Пресет', '<div class="row wrap" style="gap:18px"><span class="' + (d.presetActive >= 0 ? 't-ok' : 't-text') + '">Сейчас: ' + esc(d.current) + '</span><div class="seg">' +
    d.presets.map((n, i) => '<button class="' + (i === d.presetActive ? 'on' : '') + '" data-act="key" data-k="' + (i + 1) + '">' + esc(n) + kc(i + 1) + '</button>').join('') + '</div><span class="grow"></span>' +
    '<button class="btn sm" data-act="key" data-k="A">' + esc((d.hwKnown ? 'Рекомендуем: ' : 'Железо не определилось, рекомендуем: ') + d.reco + ' — поставить') + kc('A') + '</button></div>');
  h += '<div class="tblwrap" style="background:var(--panel)">' + rows.map((r, i) => '<div class="gfxrow' + (i === d.sel ? ' sel' : '') + '" data-act="select" data-i="' + i + '"><span>' + esc(r.name) + '</span>' +
    '<span class="step' + (r.changed ? ' chg' : '') + '"><button data-act="selkey" data-i="' + i + '" data-k="Left">‹</button><b>' + esc(r.value) + (r.changed ? ' *' : '') + '</b><button data-act="selkey" data-i="' + i + '" data-k="Right">›</button></span>' +
    '<span class="' + (r.load === 'высокая' ? 't-warn' : 't-dim') + ' sm-t">нагрузка: ' + esc(r.load) + '</span></div>').join('') + '</div>';
  h += '<div><div class="dline t-muted mono" style="margin:0">' + esc(d.detail || '') + '</div><div class="dline ' + (d.note ? 't-warn' : 't-dim') + '">' + ft(d.note || 'Пока не нажмёшь [S], в файлы игры ничего не пишется') + '</div></div>';
  return h + '</div>';
}
function generic(p) {
  let h = '<div class="stack">';
  const ls = lines(p.lines);
  if (ls) h += panel('', ls);
  if (p.items && p.items.length) h += listHtml(p.items, p.sel, p.detail);
  return h + '</div>';
}

/* ---------- install ---------- */
function renderInstall(s) {
  const i = s.install, step = i.consent ? 2 : 1;
  const W = ['Папка и проверки', 'Согласие', 'Установка', 'Готово'];
  let h = '<div class="wiz">' + W.map((w, n) => '<div class="ws ' + (n + 1 < step ? 'done' : (n + 1 === step ? 'on' : '')) + '"><span class="n">' + (n + 1 < step ? '✓' : n + 1) + '</span>' + w + '</div>' + (n < 3 ? '<span class="ln"></span>' : '')).join('') + '</div><div class="stack">';
  h += '<div class="g2">' + panel('Папка', pathbox(i.root) + '<div class="' + tc(i.folderLine.tone) + ' mt">' + esc(i.folderLine.text) + '</div><div class="' + tc(i.diskLine.tone) + '">' + esc(i.diskLine.text) + '</div><div class="mt">' + btn('P', 'Сменить папку', { sm: true }) + '</div>');
  h += panel('Моды', '<div class="modrow">' + i.mods.map((m, n) => sw(m.on, m.name, n + 1, n + 1)).join('') + '</div>') + '</div>';
  h += panel('Проверки', '<div class="checks">' + i.checks.map(c => c.status === 'pending'
    ? '<div class="chk pend">' + tf(20, 'fast sm') + '<span>' + esc(c.label) + '…</span></div>'
    : '<div class="chk ' + tc(c.status === 'ok' ? 'text' : (c.status === 'fail' ? 'bad' : 'warn')) + '">' + statusIco(c.status) + '<span>' + esc(c.text) + '</span></div>').join('') + '</div>');
  h += '<div class="' + tc(i.vpn.tone) + '">' + esc(i.vpn.text) + '</div></div>';
  return h;
}
const CONSENT = [
  ['text', 'Установщик добавит папки Anomaly, GAMMA и cache в исключения Windows Defender — так требует гайд G.A.M.M.A., иначе антивирус ломает файлы. Защиту он не выключает.'],
  ['text', 'Включит поддержку длинных путей Windows.'],
];
function consentModal(s) {
  const i = s.install, w = s.app.official;
  return modal('СОГЛАСИЕ', CONSENT.map(c => '<p class="p ' + tc(c[0]) + '">' + esc(c[1]) + '</p>').join('') +
    '<p class="p t-warn">' + esc('Убедись, что установщик скачан с официального источника: ' + w + '. Автор не отвечает за изменённые копии и файлы со сторонних сайтов. Файлы сборки бери только от тех, кому доверяешь.') + '</p>', i.keys, 'wide warn');
}

/* ---------- progress ---------- */
function renderProgress(s) {
  const g = s.progress, ph_ = g.phase;
  const hc = { running: 'muted', paused: 'warn', ratelimit: 'warn', failed: 'bad', done: 'ok' }[ph_];
  let h = '<div class="phead">' + (ph_ === 'running' ? tf(20, 'fast sm') : '') + '<span class="badge ' + tc(hc) + '">' + esc(g.head) + '</span></div><div class="pgrid">';
  h += panel('Этапы', g.stages.map(st => '<div class="step-i ' + st.state + '">' +
    (st.state === 'active' ? (ph_ === 'running' ? '<span class="ico t-accent">' + tf(14, 'fast sm') + '</span>' : icon('warn', '▸')) : statusIco(st.state === 'done' ? 'ok' : st.state)) + '<span>' + esc(st.name) + '</span></div>').join(''));
  h += '<div class="stack">' + panel('Сейчас', '<table class="items"><tbody>' + g.items.map(it => '<tr><td class="nm" title="' + esc(it.name) + '">' + esc(it.name) + '</td><td class="op">' + esc(it.op) + '</td><td class="bc">' + bar(it.pct, 'mini') + '</td><td class="vv">' + (it.pct >= 0 ? Math.round(it.pct * 100) + '%' : esc(it.mb) + ' МБ') + '</td><td class="sp2">' + (it.speed ? esc(it.speed) + ' МБ/с' : '') + '</td></tr>').join('') + '</tbody></table>' +
    (g.more > 0 ? '<div class="more-r">+ ещё ' + g.more + ' в работе</div>' : ''));
  h += panel('Всего', '<div class="tot"><div class="barline">' + bar(g.overall, 'big') + '<span class="big">' + Math.round(g.overall * 100) + '%</span></div><div class="cnt">' + esc(g.count) + '</div><div class="stats">' + (g.stats || []).map(x => '<div><small>' + esc(x.l) + '</small><span>' + esc(x.v) + '</span></div>').join('') + '</div><div class="dim">' + esc(g.net) + '</div><div class="dim">' + esc(g.log) + '</div></div>') + '</div></div>';
  return h;
}
function progressModal(s) {
  const g = s.progress, k = g.keys, o = g.overlay;
  if (!o) return '';
  if (o === 'confirmStop') return modal('ОСТАНОВИТЬ', '<p class="p t-text">' + esc(g.confirmText) + '</p>', k, 'warn');
  if (o === 'rollback') return modal('ОТКАТ ОБНОВЛЕНИЯ', '<p class="p t-accent">Возвращаю моды как были…</p><p class="p t-muted">Не закрывай окно, это займёт немного времени.</p><div class="mt">' + bar(-1) + '</div>', [], '');
  if (o === 'ratelimit') {
    const w = g.wait || { left: '', frac: 0 };
    return modal('ModDB попросил подождать', hourglass(w.frac) + '<div class="countdown">' + esc(w.left) + '</div><div class="center-t" style="text-align:center"><p class="p t-text">ModDB ограничил скорость скачивания. Это нормально —<br>потом продолжу сам.</p></div>' + bar(w.frac, 'warn'), k, 'warn');
  }
  if (o === 'failed') {
    const ls = String(g.error || '').replace(/\r/g, '').split('\n').map(x => x.trim()).filter(Boolean).slice(0, 3);
    return modal('ОШИБКА', '<p class="p t-bad">Установка остановилась с ошибкой:</p><div class="sp"></div>' + ls.map(l => '<p class="p t-text">' + esc(l) + '</p>').join(''), k, 'wide bad');
  }
  if (o === 'done') {
    return modal('ГОТОВО', '<div class="big-ok" style="margin-bottom:14px">' + statusIco('ok', true) + '<h2 class="t-accent">' + esc(g.done.title) + '</h2></div>' + lines(g.done.lines), k, 'wide ok');
  }
  if (o === 'log') return modal('ЛОГ · последние строки', '<div class="logbox" id="logbox">' + esc((g.logLines || []).slice(-15).join('\n')) + '</div>', k, 'drawer');
  return '';
}
function modal(title, body, keys, cls) {
  const drawer = /drawer/.test(cls || '');
  return '<div class="layer' + (drawer ? ' drawer' : '') + '"><div class="modal ' + (cls || '') + '"><h3>' + esc(title) + '</h3>' + body + (keys && keys.length ? '<div class="mb">' + btns(keys) + '</div>' : '') + '</div></div>';
}
function pageModal(s) {
  const p = s.page, d = p && p.data;
  if (!p || !d) return '';
  if (p.kind === 'keys') {
    if (d.capture === 1) return modal('КЛАВИШИ', '<p class="p t-warn">Отпусти все клавиши…</p>', p.keys, 'warn');
    if (d.capture > 1) return modal('КЛАВИШИ', '<p class="p t-warn">Нажми новую клавишу (мышь тоже можно). Esc — отмена, Del — снять клавишу</p>' + (d.note ? '<p class="p t-muted">' + esc(d.note) + '</p>' : ''), p.keys, 'warn');
    if (d.mode === 1) return modal('КЛАВИШИ', '<p class="p t-warn">Сохранить? [S] да  [N] нет  Esc — остаться</p>', p.keys, 'warn');
    if (d.mode === 2) return modal('КЛАВИШИ', '<p class="p t-warn">Взять клавиши хоста для ' + d.allCount + ' строк? [Enter] да  [Esc] нет</p>', p.keys, 'warn');
  }
  if (p.kind === 'gfx' && d.mode === 1) return modal('ГРАФИКА', '<p class="p t-warn">Есть несохранённые изменения: S — сохранить, Esc — выйти без сохранения</p>', p.keys, 'warn');
  return '';
}
function editModal(e) {
  return '<div class="layer"><div class="modal wide"><h3>' + esc(e.title) + '</h3><div class="hint">' + esc(e.hint) + '</div><div class="field"><label>' + esc(e.label) + '</label><input id="editin" spellcheck="false" autocomplete="off"></div>' +
    '<div class="msg ' + tc(e.msg && e.msg.tone) + '" style="min-height:20px">' + (e.msg ? esc(e.msg.text) : '') + '</div><div class="hints" style="margin-top:6px">Ctrl+V — заменить путь · Ctrl+A — выделить всё · Esc — отмена</div>' +
    '<div class="mb"><button class="btn" data-act="paste">Вставить' + kc('Ctrl+V') + '</button>' + (e.browse ? '<button class="btn" data-act="browse">Обзор…</button>' : '') + '<span class="grow"></span>' +
    '<button class="btn" data-act="editCancel">Отмена' + kc('Esc') + '</button><button class="btn primary" data-act="edit">Дальше' + kc('Enter') + '</button></div></div></div>';
}

/* ---------- main render ---------- */
function setHtml(el, h) { if (el._h === h) return false; el._h = h; el.innerHTML = h; return true; }
function ensureShell() {
  const app = $('#app');
  if (app.firstChild) return;
  app.innerHTML = '<aside class="side" id="side"></aside><section class="main"><div id="simbar"></div><div class="topbar" id="top"></div><div id="banner"></div><div class="content" id="content"></div>' +
    '<div class="actionbar"><div class="tz"><div class="toast" id="toast"></div></div><div class="btns" id="btns"></div></div></section><div id="layer"></div>';
}
function render(s) {
  S = s;
  ensureShell();
  const a = s.app;
  setHtml($('#side'), renderSide(s));
  setHtml($('#simbar'), a.sim ? '<div class="simbar">РЕЖИМ ИМИТАЦИИ — ничего не качается и не ставится</div>' : '');

  let title = '', sub = '', body = '', keys = null, fit = false;
  if (s.screen === 'install' && s.install) { title = 'Установка G.A.M.M.A.'; sub = s.install.consent ? 'Шаг 2 — согласие' : 'Шаг 1 — папка, моды и проверки'; body = renderInstall(s); keys = s.install.consent ? [] : s.install.keys; }
  else if (s.screen === 'progress' && s.progress) { title = s.progress.title; sub = ''; body = renderProgress(s); keys = s.progress.overlay ? [] : s.progress.keys; }
  else if (s.job) { title = 'Ждём'; sub = ''; body = renderJob(s); keys = [{ k: 'Esc', label: 'Отмена' }]; }
  else if (s.page) {
    const p = s.page; title = p.title; sub = p.sub || '';
    body = (KINDS[p.kind] || generic)(p); keys = pageModal(s) ? [] : (p.keys || []).filter(x => (INLINE[p.kind] || []).indexOf(x.k) < 0); fit = p.kind === 'keys' || (p.kind === 'logs' && !!(p.data && p.data.view));
  } else { title = 'Главная'; sub = 'Что делаем?'; body = renderHome(s); keys = [{ k: 'Esc', label: 'Выход' }]; }

  const b = (s.hub && s.hub.status && s.hub.status.build) || a.build;
  let chipsH = '';
  if (a.root) chipsH += '<span class="chip" title="' + esc(a.root) + '"><b>Папка</b>' + esc(a.root) + '</span>';
  if (b) chipsH += '<span class="chip t-ok"><b>Сборка</b>' + esc(String(b.id).slice(0, 8)) + ' ✓</span>';
  if (s.page && s.page.data && s.page.data.profile && /^addMod/.test(s.page.kind)) chipsH += '<span class="chip"><b>Профиль</b>«' + esc(s.page.data.profile) + '»</span>';
  setHtml($('#top'), '<div class="tt"><h1>' + esc(title) + '</h1><div class="sub">' + esc(sub) + '</div></div><div class="chips">' + chipsH + '</div>');
  setHtml($('#banner'), s.banner ? '<div style="padding:18px 28px 0"><div class="banner ' + tc(s.banner.tone) + '"><span class="bt">' + ft(s.banner.text) + '</span>' + (s.banner.menu != null ? '<button class="btn sm primary" data-act="menu" data-i="' + s.banner.menu + '">' + esc(s.banner.label) + '</button>' : (s.banner.key ? btn(s.banner.key, s.banner.label, { sm: true, primary: true }) : '')) + '</div></div>' : '');
  const c = $('#content');
  c.classList.toggle('fit', fit);
  const pre0 = $('#logpre'), lgl0 = $('.lglist', c);
  const keepPre = pre0 ? { name: pre0.dataset.name, top: pre0.scrollTop, stick: pre0.scrollHeight - pre0.scrollTop - pre0.clientHeight < 28 } : null, keepList = lgl0 ? lgl0.scrollTop : 0;
  if (setHtml(c, body)) {
    const pre1 = $('#logpre'), lgl1 = $('.lglist', c);
    if (lgl1) lgl1.scrollTop = keepList;
    if (pre1) pre1.scrollTop = (!keepPre || keepPre.name !== pre1.dataset.name || keepPre.stick) ? pre1.scrollHeight : keepPre.top;   // sticks to the bottom unless the user scrolled up
    const sel = c.querySelector('.sel, .row.sel');
    const key = s.screen + (s.page ? s.page.kind : '') + (s.page ? (s.page.sel != null ? s.page.sel : (s.page.data && s.page.data.sel)) : '');
    if (sel && key !== lastSelKey && s.page) sel.scrollIntoView({ block: 'nearest' });
    lastSelKey = key;
  }
  setHtml($('#btns'), btns(keys));
  $('#btns').classList.toggle('compact', (keys || []).length >= 5);

  let layer = '';
  if (s.screen === 'install' && s.install && s.install.consent) layer += consentModal(s);
  if (s.screen === 'progress' && s.progress) layer += progressModal(s);
  layer += pageModal(s);
  if (s.edit) layer += editModal(s.edit);
  const L = $('#layer'), old = $('#editin');
  const typed = old ? old.value : null;
  const fresh = setHtml(L, layer);
  if (s.edit) {
    // the input is refilled only when the backend replaced the text (seq changed): never while the user types
    const inp = $('#editin');
    if (fresh) {
      inp.value = (typed != null && s.edit.seq === lastEditSeq) ? typed : s.edit.text;
      inp.focus(); inp.setSelectionRange(inp.value.length, inp.value.length);
    } else if (inp && s.edit.seq !== lastEditSeq) { inp.value = s.edit.text; }
    lastEditSeq = s.edit.seq;
  } else lastEditSeq = null;
  const lb = $('#logbox'); if (lb) lb.scrollTop = lb.scrollHeight;

  const t = $('#toast');
  if (s.toast && s.toast.text) {
    const k = s.toast.text + '|' + s.toast.tone;
    if (t._k !== k) { t._k = k; t.className = 'toast show ' + tc(s.toast.tone); t.innerHTML = ft(s.toast.text); }
  } else if (t._k) { t._k = null; t.classList.remove('show'); }
}
function fillEdit(path) { const i = $('#editin'); if (i) { i.value = path; i.focus(); } }

/* ---------- input ---------- */
document.addEventListener('click', e => {
  const el = e.target.closest('[data-act]');
  if (!el) return;
  const act = el.dataset.act, i = el.dataset.i != null ? +el.dataset.i : undefined;
  if (document.activeElement && document.activeElement.tagName === 'BUTTON') document.activeElement.blur();
  if (act === 'key') bridge.send(el.dataset.nav ? { a: 'key', k: el.dataset.k, shift: false, nav: true } : { a: 'key', k: el.dataset.k, shift: false });
  else if (act === 'menu') bridge.send({ a: 'menu', i });
  else if (act === 'select') bridge.send({ a: 'select', i });
  else if (act === 'selenter') { bridge.send({ a: 'select', i }); bridge.send({ a: 'key', k: 'Enter', shift: false }); }
  else if (act === 'selkey') { bridge.send({ a: 'select', i }); bridge.send({ a: 'key', k: el.dataset.k, shift: false }); }
  else if (act === 'edit') bridge.send({ a: 'edit', text: $('#editin') ? $('#editin').value : '' });
  else if (act === 'editCancel') bridge.send({ a: 'editCancel' });
  else if (act === 'paste') bridge.send({ a: 'paste' });
  else if (act === 'browse') bridge.send({ a: 'browse' });
  else if (act === 'uiscale') bridge.send({ a: 'uiScale', v: +el.dataset.v });
  else if (act === 'copy') { try { navigator.clipboard.writeText(el.dataset.v); } catch (x) { /* no clipboard on file:// in some browsers */ } }
});
// the scale slider: the label follows while dragging, the zoom is applied on release
document.addEventListener('input', e => { if (e.target && e.target.id === 'uiscale') { const l = $('#uiscaleval'); if (l) l.textContent = e.target.value + ' %'; } });
document.addEventListener('change', e => { if (e.target && e.target.id === 'uiscale') bridge.send({ a: 'uiScale', v: +e.target.value }); });
document.addEventListener('dblclick', e => {
  const el = e.target.closest('[data-dbl]');
  if (el) bridge.send({ a: 'key', k: 'Enter', shift: false });
});
const KM = { Enter: 'Enter', Escape: 'Esc', ArrowUp: 'Up', ArrowDown: 'Down', ArrowLeft: 'Left', ArrowRight: 'Right', PageUp: 'PageUp', PageDown: 'PageDown', Home: 'Home', End: 'End', Delete: 'Del', Tab: 'Tab' };
document.addEventListener('keydown', e => {
  if (e.key === 'F5') { e.preventDefault(); if (S && !S.edit) bridge.send({ a: 'key', k: 'F5', shift: false }); return; }
  if (!S) return;
  const inInput = e.target && e.target.tagName === 'INPUT';
  if (S.edit) {
    if (e.key === 'Enter') { e.preventDefault(); bridge.send({ a: 'edit', text: $('#editin') ? $('#editin').value : '' }); }
    else if (e.key === 'Escape') { e.preventDefault(); bridge.send({ a: 'editCancel' }); }
    else if (!inInput && e.ctrlKey && e.code === 'KeyV') { e.preventDefault(); bridge.send({ a: 'paste' }); }
    return;
  }
  if (e.ctrlKey || e.altKey || e.metaKey || inInput) return;
  let k = KM[e.key];
  if (!k) { const m = /^Key([A-Z])$/.exec(e.code) || /^(?:Digit|Numpad)(\d)$/.exec(e.code); if (m) k = m[1]; }
  if (!k) return;
  e.preventDefault();
  if (S.page && S.page.kind === 'shots' && S.page.data && (S.page.data.files || []).length) {   // the grid: arrows move by one picture, up / down by a row
    if (k === 'Left') k = 'Up'; else if (k === 'Right') k = 'Down';
    else if (k === 'Up' || k === 'Down') { const g = $('.sgrid'), n = g ? getComputedStyle(g).gridTemplateColumns.split(' ').length : 1; for (let i = 1; i < n; i++) bridge.send({ a: 'key', k, shift: false }); }
  }
  bridge.send({ a: 'key', k, shift: e.shiftKey });
});
window.addEventListener('load', () => bridge.send({ a: 'ready' }));
})();
