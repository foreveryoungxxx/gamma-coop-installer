/* G.A.M.M.A. Coop - mock backend for the HTML mockup: fixtures, transitions, fake progress, "Экраны макета" panel, fake window frame.
   Active only when there is no WebView2 host. */
(function () {
'use strict';
if (window.chrome && window.chrome.webview) return;

const clone = o => JSON.parse(JSON.stringify(o));
const L = (t, c) => ({ t, c: c || 'text' });
const ROOT = 'D:\\GAMES\\STALKER_GAMMA';
const OFFICIAL = 'github.com/foreveryoungxxx/gamma-coop-installer';
const M = { sim: true, win: true, cur: null, name: null, timers: [], editCtx: null, flow: 'load', intBad: false, saveToggle: false, profile: 'GAMMA Coop', play: 'GAMMA Coop', toastT: null, inst: null, keys: null, gfx: null, pm: null, jobBack: 'home' };

/* ---------- snapshot helpers ---------- */
function base(o) {
  return Object.assign({
    app: { version: 'Alpha 2', gamma: '0.9.5', xr: '1.5', sim: M.sim, official: OFFICIAL, play: { profile: M.play, can: true, why: '' }, root: ROOT, build: { id: '3fa91c07be42' } },
    screen: 'hub', locked: false, toast: null, banner: null, hub: null, job: null, page: null, edit: null, install: null, progress: null,
  }, o);
}
function page(kind, title, o) {
  return Object.assign({ kind, title, sub: '', lines: [], items: null, sel: 0, detail: [], keys: [], data: null }, o);
}
const K = (k, label, extra) => Object.assign({ k, label }, extra || {});
const ESC_BACK = K('Esc', 'Назад');
const pageSnap = (p, o) => base(Object.assign({ page: p }, o || {}));
const jobSnap = (title, label, pct) => base({ locked: true, job: { title, pct, label } });

const BUILD_STATUS = { build: { id: '3fa91c07be42', when: '26.11.2026 14:05', source: 'HOST-PC' }, sync: { tone: 'warn', text: 'Игра отличается от сборки хоста (3 модов) — смотри [5]' } };
const homeSnap = (o, st) => base(Object.assign({ hub: { sel: 1, status: st || BUILD_STATUS } }, o || {}));

const playProfilePage = () => page('playProfile', 'ПРОФИЛЬ ДЛЯ ИГРЫ', { sub: 'С каким профилем Mod Organizer открывается игра', sel: ['G.A.M.M.A', 'GAMMA Coop', 'GAMMA COOP STABLE'].indexOf(M.play),
  lines: [L('Выбери профиль MO2, с которым игру открывают кнопка «Запустить G.A.M.M.A.» и ярлык «GAMMA Coop».')], items: ['G.A.M.M.A', 'GAMMA Coop', 'GAMMA COOP STABLE'],
  data: { profiles: ['G.A.M.M.A', 'GAMMA Coop', 'GAMMA COOP STABLE'].map(n => ({ name: n, play: n === M.play, mo2: n === 'G.A.M.M.A', coop: n === 'GAMMA Coop' })),
    note: 'Сборки от хоста ставятся в профиль «GAMMA Coop». Если выберешь другой профиль, перед игрой может появиться предупреждение, что игра отличается от сборки хоста.' },
  keys: [K('Esc', 'Назад'), K('Enter', 'Играть в этом профиле', { primary: true })] });
const MODS5 = ['xrRazom Co-op', 'Faction-Based Voiced Actor', 'Discord RPC', 'GAMMA Coop - Silent Inspect Voice', 'xrRazom - Saiga M2 world position fix'];
const BUILDS = [
  { when: '26.11.2026 14:05', source: 'HOST-PC', mods: MODS5, where: 'Загрузки', installed: false, appNote: '', path: 'C:\\Users\\Player\\Downloads\\GAMMA_Coop_build_20261126-1405.zip', id: '3fa91c07be42', sizeMb: '204.8' },
  { when: '24.11.2026 21:40', source: 'HOST-PC', mods: MODS5.slice(0, 4), where: 'LocalSend', installed: true, appNote: 'установщик хоста Alpha 1 (у тебя Alpha 2)', path: 'C:\\Users\\Player\\Documents\\LocalSend\\GAMMA_Coop_build_20261124-2140.zip', id: '9c1de2a477b0', sizeMb: '198.3' },
];
const buildListPage = () => page('buildList', 'ФАЙЛ СБОРКИ', { sub: 'Что загрузить', sel: 0, lines: [L('Нашёл сборки, новые сверху:')], items: BUILDS.map(b => b.when), data: { builds: clone(BUILDS) },
  keys: [K('Esc', 'Назад'), K('P', 'Свой путь'), K('Enter', 'Загрузить эту', { primary: true })] });
const buildListEmpty = () => page('buildList', 'ФАЙЛ СБОРКИ', { sub: 'Что загрузить', lines: [L('Не нашёл файл сборки (GAMMA_Coop_build_….zip).', 'warn'), L('', 'text'),
  L('Положи его в «Загрузки» (или туда, куда LocalSend сохраняет файлы) и нажми [R] — поищу снова.'), L('Или укажи путь к файлу: [P] / Ctrl+V.')],
  data: { builds: [] }, keys: [K('Esc', 'Назад'), K('P', 'Свой путь'), K('R', 'Искать снова', { primary: true })] });

const diffData = (o) => Object.assign({
  from: { when: '26.11.2026 14:05', source: 'HOST-PC', id: '3fa91c07be42' },
  add: ['Faction-Based Voiced Actor', 'xrRazom - Saiga M2 world position fix'], update: ['xrRazom Co-op', 'GAMMA Coop - Silent Inspect Voice'], remove: ['Old Custom Mod'], keep: ['Discord RPC'],
  bin: true, gd: true, cfgCount: 41, gamma: { same: false, diff: ['Stalker_GAMMA', 'gamma_large_files_v2'], hint: '', canUpdate: true }, coopProfile: true, keys: { has: true, take: false },
}, o || {});
function diffPage(d) {
  const diff = !d.gamma.same;
  const ks = [K('Esc', 'Назад')];
  if (diff) ks.push(K('U', d.gamma.canUpdate ? 'Обновить G.A.M.M.A. до его версии' : 'Полная синхронизация базы'));
  ks.push(K('Enter', diff ? 'Применить как есть' : 'Применить', { primary: true }));
  return page('diff', 'ЧТО ИЗМЕНИТСЯ', { sub: 'Сборка ещё не применена — проверь список', data: d, keys: ks,
    lines: [L('Сборка от ' + d.from.when + ', с компьютера ' + d.from.source + ', id ' + d.from.id)] });
}
const samePage = (gd) => page('same', 'ЧТО ИЗМЕНИТСЯ', { sub: 'Изменений нет', lines: [L('✓ Уже актуально — эта сборка уже применена.', 'ok')],
  data: { from: { when: '26.11.2026 14:05', source: 'HOST-PC', id: '3fa91c07be42' }, gamma: gd || { same: true, diff: [], hint: '', canUpdate: true } },
  keys: gd ? [K('Esc', 'Назад'), K('U', 'Обновить G.A.M.M.A. до его версии')] : [K('Esc', 'Назад')] });
const fullSyncPage = () => page('fullSync', 'ПОЛНАЯ СИНХРОНИЗАЦИЯ БАЗЫ G.A.M.M.A.', { sub: 'Долго и тяжело — подтверди',
  lines: [L('Полная синхронизация базы G.A.M.M.A.: ~32 ГБ загрузки, нужно 40+ ГБ свободного места, займёт ~1 час; не прерывай.', 'warn'), L('', 'text'),
    L('Это полная установка поверх твоей G.A.M.M.A. до версии отправителя. Откатить её нельзя (слишком много файлов) — но если прервётся, установщик продолжит с места. После неё [U] станет быстрым и с защитой от обрыва.')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Начать', { primary: true })] });
const closeGamePage = () => page('closeGame', 'ЗАКРОЙ ИГРУ', { sub: 'Игра и Mod Organizer мешают',
  lines: [L('Сейчас запущены игра или Mod Organizer 2.', 'warn'), L('', 'text'), L('Закрой игру и MO2 — я проверяю каждые 2 секунды и продолжу сам.')], keys: [K('Esc', 'Отмена')] });
const profPage = () => page('profilePick', 'СОХРАНИТЬ СБОРКУ — ИЗ КАКОГО ПРОФИЛЯ', { sub: 'Профиль MO2, моды которого получат друзья', sel: 1,
  lines: [L('Выбери профиль MO2, моды которого получат друзья. Сейчас в MO2 выбран: «GAMMA Coop».')], items: ['G.A.M.M.A', 'G.A.M.M.A. Coop   ← выбран в MO2', 'GAMMA COOP STABLE'],
  keys: [K('Esc', 'Назад'), K('Enter', 'Собрать из этого профиля', { primary: true })] });
const SAVED_WARN = 'Отправь этот файл друзьям (например через LocalSend). У них: ярлык «GAMMA Coop» с зажатым Shift → [2] Загрузить сборку (или просто запуск ярлыка — он сам предложит обновиться).';
const savedPage = (prof) => page('saved', 'СБОРКА ГОТОВА', { sub: 'Файл лежит на рабочем столе',
  lines: [L('✓ Файл сборки сохранён', 'ok'), L('C:\\Users\\Player\\Desktop\\GAMMA_Coop_build_20261126-1405.zip', 'accent'), L('', 'text'), L(SAVED_WARN, 'warn')],
  data: { path: 'C:\\Users\\Player\\Desktop\\GAMMA_Coop_build_20261126-1405.zip', profile: prof, sizeMb: '204.8', files: 8317, id: '3fa91c07be42', hasFiles: true, mods: MODS5 },
  keys: [K('O', 'Показать в папке'), K('R', 'Переименовать профиль'), K('Enter', 'В меню'), K('S', 'Отправить через LocalSend', { primary: true })] });
const intData = bad => ({ ok: !bad, stats: 'модов 578, файлов 71696, за 1.7 с', how: 'сверка со списком файлов хоста (сборка 3fa91c07be42)',
  bad: bad ? [{ name: '312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team', what: 'нет файлов: 3, другие: 1 из 940', example: 'gamedata/configs/items/weapons/groza_new_sounds.ltx (нет файла)' },
    { name: 'G.A.M.M.A. UI', what: 'содержимое другое: 2 из 310', example: 'gamedata/configs/ui/ui_custom_msgs.xml (содержимое другое)' }] : [],
  askHost: 'Попроси хоста: Сохранить моды для починки → 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI',
  copyPath: bad ? 'C:\\Users\\Player\\Downloads\\GAMMA_Coop_report_20261126-1500.txt' : '', reportPath: '' });
const integrityPage = bad => page('integrity', 'ЦЕЛОСТНОСТЬ МОДОВ', { sub: bad ? 'Есть что чинить' : 'Всё на месте', data: intData(bad),
  lines: [L(bad ? '✗ Найдены проблемы в модах: 2' : '✓ Всё целое — не нашёл ни пропавших, ни изменённых файлов', bad ? 'bad' : 'ok')],
  keys: bad ? [K('O', 'Показать отчёт'), K('Enter', 'В меню', { primary: true })] : [K('Enter', 'В меню', { primary: true })] });
const repairConfirmPage = () => page('repairConfirm', 'ПОЧИНИТЬ КООП', { sub: 'Моды кооп из последней сборки',
  lines: [L('Переставлю моды кооп из самой новой сборки:'), L('26.11.2026 14:05 · с HOST-PC · модов 5 · Загрузки · установщик хоста Alpha 2', 'accent'), L(BUILDS[0].path, 'muted'), L('', 'text'),
    L('Старые файлы не удаляются — они переедут в резерв (GAMMA Coop\\backup).', 'muted')], keys: [K('Esc', 'Назад'), K('Enter', 'Починить', { primary: true })] });
const repairOfferPage = () => page('repairOffer', 'ФАЙЛ ПОЧИНКИ ОТ ХОСТА', { sub: 'Хост прислал файл с модами',
  lines: [L('Нашёл файл починки: 26.11.2026 15:10 · с HOST-PC · Загрузки · 61.4 МБ'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_repair_20261126-1510.zip', 'muted'),
    L('Моды (2): 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI', 'accent'), L('', 'text'), L('Эти папки модов заменятся целиком, твои старые уйдут в резерв (GAMMA Coop\\backup).', 'muted')],
  keys: [K('Esc', 'Назад'), K('S', 'Пропустить'), K('Enter', 'Применить файл починки', { primary: true })] });
const pendingPage = () => page('pending', 'ОБНОВЛЕНИЕ НЕ ЗАКОНЧЕНО', { sub: 'Прошлый запуск оборвался',
  lines: [L('Прошлое обновление G.A.M.M.A. оборвалось (2026-11-26 14:12): часть модов может остаться наполовину заменённой — игра тогда вылетает с ошибкой вроде «Can\'t find include file».', 'warn'), L('', 'text'),
    L('Старые моды лежат в резерве (D:\\GAMES\\STALKER_GAMMA\\GAMMA Coop\\backup\\20261126-1412) — верну их как были. Это безопасно.'), L('', 'text'),
    L('Или продолжить обновление с места (файл сборки GAMMA_Coop_build_20261126-1405.zip): [U] — откроется обычный экран загрузки сборки, там снова [U].', 'muted')],
  keys: [K('Esc', 'В меню'), K('U', 'Продолжить'), K('Enter', 'Вернуть как было (рекомендую)', { primary: true })] });
const errorPage = () => page('error', 'Файл сборки не открывается', { sub: 'Ничего не поменялось',
  lines: [L('C:\\Users\\Player\\Downloads\\build.zip — это не файл сборки или он повреждён.', 'bad'), L('', 'text'), L('Ничего не изменено.')], keys: [K('Enter', 'В меню', { primary: true })] });
const infoPage = () => page('info', 'КЛАВИШИ СОХРАНЕНЫ', { sub: 'Готово', lines: [L('Клавиши записаны в файлы игры. Старые версии лежат в резерве (GAMMA Coop\\backup).', 'ok')], keys: [K('Enter', 'В меню', { primary: true })] });
const gfxSavedPage = () => page('info', 'ГРАФИКА СОХРАНЕНА', { sub: 'Готово', lines: [L('Настройки графики записаны в файлы игры.', 'ok')], keys: [K('Enter', 'В меню', { primary: true })] });
const unknownPage = () => page('mystery', 'НОВЫЙ ЭКРАН', { sub: 'Такого вида в макете нет — рисуется общим шаблоном',
  lines: [L('Этот экран ещё не получил своего оформления.', 'muted'), L('', 'text'), L('Но заголовок, строки с цветами, список и кнопки работают.', 'text'), L('C:\\Users\\Player\\Downloads', 'accent'), L('Предупреждение в тоне warn.', 'warn')],
  items: ['Первый пункт списка', 'Второй пункт списка', 'Третий пункт списка'], sel: 1, detail: ['Подробности выбранного пункта', 'Ещё одна строка подробностей'],
  keys: [K('Esc', 'Назад'), K('U', 'Дополнительно'), K('Enter', 'Выбрать', { primary: true })] });
const crashList = ['2026-11-26 13:58  Out of memory (VRAM)', '2026-11-25 22:14  Can\'t find include file', '2026-11-24 19:03  причина не определена'];
const crashesPage = empty => page('crashes', 'ВЫЛЕТЫ', { sub: 'Логи сохраняются сами',
  lines: [L('Сохраняются сюда: D:\\GAMES\\STALKER_GAMMA\\GAMMA Coop\\crash_logs', 'muted'), L('Логи сохраняются, когда открыт этот хаб или ярлык GAMMA Coop. Запускай игру через ярлык GAMMA Coop — тогда лог сохранится сразу после вылета.', 'warn'), L('', 'text')].concat(empty ? [L('Вылетов не найдено')] : []),
  items: empty ? null : crashList.slice(), sel: 0, keys: empty ? [K('Esc', 'Назад')] : [K('Esc', 'Назад'), K('O', 'Открыть папку'), K('Enter', 'Открыть папку', { primary: true })] });
const helperPage = empty => page('repairHelper', 'СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ', { sub: 'Для хоста: файл починки по отчёту друга',
  lines: empty ? [L('Не нашёл отчётов друзей (GAMMA_Coop_report_….txt).', 'warn'), L('', 'text'),
    L('Друг делает [5] Проверить целостность — отчёт появится у него в «Загрузки». Пусть пришлёт его тебе (LocalSend) и положи в свои «Загрузки», потом [R].'), L('Или укажи путь к отчёту ([P]), или выбери моды сам ([M]).')]
    : [L('Нашёл отчёты друзей, новые сверху — по какому собрать моды?')],
  items: empty ? null : ['GAMMA_Coop_report_20261126-1500.txt · Загрузки · модов 2', 'GAMMA_Coop_report_20261125-0910.txt · LocalSend · модов 1'], sel: 0,
  detail: ['Моды: 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI'],
  keys: empty ? [K('Esc', 'Назад'), K('R', 'Искать снова'), K('P', 'Путь к отчёту'), K('M', 'Выбрать моды сам')] : [K('Esc', 'Назад'), K('P', 'Путь к отчёту'), K('M', 'Моды сам'), K('Enter', 'Собрать по этому отчёту', { primary: true })] });
const repairBuildConfirmPage = () => page('repairBuildConfirm', 'СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ', { sub: 'Проверь список модов',
  lines: [L('Соберу файл починки из твоей игры (только чтение) — моды (2):'), L('312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI', 'accent'), L('', 'text'),
    L('У друга эти папки модов целиком заменятся твоими (его старые уйдут в резерв). Настройки MCM тоже станут как у тебя, но клавиши MCM у друга останутся свои.', 'muted')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Собрать', { primary: true })] });
const repairDonePage = () => page('repairDone', 'ФАЙЛ ПОЧИНКИ ГОТОВ', { sub: 'Можно отправлять другу',
  lines: [L('✓ Файл починки сохранён', 'ok'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_repair_20261126-1510.zip', 'accent'), L('Модов в нём: 2', 'muted'), L('', 'text'),
    L('Отправь его другу (например через LocalSend). У него: ярлык «GAMMA Coop» с зажатым Shift → [4] Починить кооп (или [2]) — установщик сам найдёт файл и заменит эти моды.', 'warn')],
  keys: [K('O', 'Показать файл в папке'), K('Enter', 'В меню', { primary: true })] });
const basePlanPage = () => page('basePlan', 'ФАЙЛ БАЗЫ G.A.M.M.A. ДЛЯ ДРУГА', { sub: 'Для хоста: база G.A.M.M.A. одним файлом',
  lines: [L('Соберу файл с базой G.A.M.M.A. из твоей игры (файлы игры только читаются):'), L('  Stalker_GAMMA — версия aaaaaaa', 'ok'), L('  gamma_large_files_v2 — версия bbbbbbb', 'ok'), L('', 'text'),
    L('Файл большой (около 5–6 ГБ), сборка идёт десятки минут и нужно столько же свободного места в «Загрузки». Нужен другу только если установщик у него при [U] пишет, что базу придётся качать с GitHub.', 'muted')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Собрать', { primary: true })] });
const basePlanWarn = () => page('basePlan', 'ФАЙЛ БАЗЫ G.A.M.M.A. ДЛЯ ДРУГА', { sub: 'Для хоста: база G.A.M.M.A. одним файлом',
  lines: [L('Соберу файл с базой G.A.M.M.A. из твоей игры (файлы игры только читаются):'), L('  Stalker_GAMMA — версия aaaaaaa', 'ok'), L('  gamma_large_files_v2 — версии bbbbbbb нет в твоих папках G.A.M.M.A., пропущу', 'warn'), L('', 'text'),
    L('Файл большой (около 5–6 ГБ), сборка идёт десятки минут и нужно столько же свободного места в «Загрузки». Нужен другу только если установщик у него при [U] пишет, что базу придётся качать с GitHub.', 'muted')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Собрать', { primary: true })] });
const baseDonePage = () => page('baseDone', 'ФАЙЛ БАЗЫ ГОТОВ', { sub: 'Можно отправлять другу',
  lines: [L('✓ Файл базы сохранён', 'ok'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_base_bbbbbbb.zip', 'accent'), L('Размер: 5.7 ГБ', 'muted'), L('', 'text'),
    L('Отправь этот файл другу (LocalSend). Он нужен, только если установщик у друга при [U] пишет, что базу придётся качать с GitHub.', 'warn')],
  keys: [K('O', 'Показать файл в папке'), K('Enter', 'В меню', { primary: true })] });

/* ---------- keys model ---------- */
const KEYDEF = [
  { h: 'Движение' },
  { id: 'forward', name: 'Вперёд', mine: 'W', host: 'W' }, { id: 'back', name: 'Назад', mine: 'S', host: 'S' },
  { h: 'Инвентарь и КПК' },
  { id: 'inventory', name: 'Инвентарь', mine: 'I', host: 'I' }, { id: 'inventory2', name: 'Инвентарь (вторая клавиша)', mine: 'Tab', host: 'Tab' },
  { id: 'pda_taskboard/taskboard_key', name: 'Доска заданий', mine: 'J', host: 'J', mcm: true },
  { h: 'Бой' },
  { id: 'wpn_fire', name: 'Огонь', mine: 'Mouse 1', host: 'Mouse 1' },
  { id: 'custom21', name: 'Быстрое действие 21', mine: 'Left Alt', host: 'F8', flag: '!', note: 'Эта клавиша занята ещё и в MCM: Автолутер: клавиша' },
  { id: 'custom23', name: 'Быстрое действие 23', mine: 'J', host: 'J', flag: '?', note: 'Возможный конфликт: такая же клавиша у «Доска заданий» (MCM)' },
  { h: 'Моды (MCM)' },
  { id: 'auto_looter/looter_key', name: 'Автолутер: клавиша', mine: 'Left Alt', host: '`', mcm: true, flag: '!', note: 'Конфликт с «Быстрое действие 21»' },
  { id: 'fftd/gen/squad_tp_bind', name: 'Вызов отряда', mine: '—', host: '—', mcm: true },
];
function keysInit() {
  M.keys = { sel: 1, onlyConf: false, showAll: false, capture: 0, mode: 0, allCount: 0, note: '', hasHost: true,
    rows: KEYDEF.map(r => r.h ? { header: true, name: r.h } : Object.assign({ orig: r.mine, changed: false, hostDiff: r.mine !== r.host }, r)) };
}
function keysView() {
  const m = M.keys, out = [];
  m.rows.forEach(r => {
    if (r.header) { out.push({ header: true, name: r.name }); return; }
    if (m.onlyConf ? !!r.flag : (m.showAll || !r.mcm || r.flag)) out.push(r);
  });
  return out.filter((r, i) => !r.header || (out[i + 1] && !out[i + 1].header));
}
function keysPage() {
  const m = M.keys, view = keysView();
  if (m.sel >= view.length) m.sel = view.length - 1;
  if (view[m.sel] && view[m.sel].header) m.sel = Math.min(view.length - 1, m.sel + 1);
  const real = m.rows.filter(r => !r.header), ch = real.filter(r => r.changed).length;
  const hostN = real.filter(r => r.hostDiff).length;
  let ks;
  if (m.capture) ks = [K('Esc', 'Отмена'), K('Del', 'Снять клавишу', { danger: true })];
  else if (m.mode === 1) ks = [K('N', 'Нет'), K('Esc', 'Остаться'), K('S', 'Да, сохранить', { primary: true })];
  else if (m.mode === 2) ks = [K('Esc', 'Нет'), K('Enter', 'Да', { primary: true })];
  else ks = [K('Esc', 'Назад'), K('Del', 'Снять', { danger: true }), K('T', 'Как у хоста'), K('A', 'Все как у хоста'), K('S', 'Сохранить'), K('Enter', 'Сменить', { primary: true })];
  return page('keys', 'КЛАВИШИ', { sub: 'Управление игры и MCM', keys: ks, data: {
    hasHost: m.hasHost, hostFrom: m.hasHost ? 'HOST-PC, сборка от 26.11.2026 14:05' : '', rows: view.map(r => r.header ? r : { name: r.name, id: r.id, mine: r.mine, host: r.host, changed: r.changed, hostDiff: r.mine !== r.host, flag: r.flag || ' ', note: r.note || '', mcm: !!r.mcm }),
    sel: m.sel, onlyConf: m.onlyConf, showAll: m.showAll, conflicts: Math.ceil(real.filter(r => r.flag === '!').length / 2), possible: real.filter(r => r.flag === '?').length, changed: ch,
    capture: m.capture, mode: m.mode, allCount: hostN, note: m.note, } });
}
const keysSnap = () => pageSnap(keysPage());

/* ---------- graphics model ---------- */
const GDEF = [
  { name: 'Режим экрана', cmd: 'rs_screenmode', opts: ['Окно', 'Окно без рамки', 'Полный экран'], cur: 1, loads: ['низкая'] },
  { name: 'Разрешение', cmd: 'vid_mode', opts: ['1280x720', '1600x900', '1920x1080', '2560x1440'], cur: 2, loads: ['низкая', 'средняя', 'высокая', 'высокая'] },
  { name: 'Вертикальная синхронизация', cmd: 'rs_v_sync', opts: ['выкл', 'вкл'], cur: 0, loads: ['низкая'] },
  { name: 'Лимит кадров', cmd: 'r__framelimit', opts: ['нет', '60', '120', '144'], cur: 0, loads: ['низкая'] },
  { name: 'Поле зрения (FOV)', cmd: 'fov', opts: ['85', '90', '95', '100'], cur: 2, loads: ['низкая', 'низкая', 'средняя', 'средняя'] },
  { name: 'Дальность прорисовки', cmd: 'rs_vis_distance', opts: ['0.6', '0.8', '1.0', '1.2'], cur: 2, pre: [0, 1, 2, 3], loads: ['низкая', 'средняя', 'средняя', 'высокая'] },
  { name: 'Детализация геометрии', cmd: 'r__geometry_lod', opts: ['1.0', '1.25', '1.5', '2.0'], cur: 2, pre: [0, 1, 2, 3], loads: ['низкая', 'средняя', 'средняя', 'высокая'] },
  { name: 'Анизотропная фильтрация', cmd: 'r__tf_aniso', opts: ['4x', '8x', '16x'], cur: 2, pre: [0, 1, 2, 2], loads: ['низкая', 'низкая', 'средняя'] },
  { name: 'Плотность травы', cmd: 'r__detail_density', opts: ['0.4', '0.6', '0.8', '1.0'], cur: 2, pre: [0, 1, 2, 3], loads: ['низкая', 'средняя', 'средняя', 'высокая'] },
  { name: 'Дальность травы', cmd: 'r__detail_radius', opts: ['60', '75', '90', '110'], cur: 2, pre: [0, 1, 2, 3], loads: ['низкая', 'средняя', 'средняя', 'высокая'] },
  { name: 'Тени травы', cmd: 'r__enable_grass_shadow', opts: ['выкл', 'вкл'], cur: 0, pre: [0, 0, 0, 1], loads: ['низкая', 'высокая'] },
  { name: 'Качество теней солнца', cmd: 'r2_sun_quality', opts: ['низкое', 'среднее', 'высокое', 'максимум'], cur: 1, pre: [0, 1, 2, 3], loads: ['низкая', 'средняя', 'высокая', 'высокая'] },
  { name: 'Сглаживание SMAA', cmd: 'r2_smaa', opts: ['выкл', 'вкл'], cur: 0, pre: [0, 0, 1, 1], loads: ['низкая', 'средняя'] },
];
const PRESETS = ['Слабый', 'Средний', 'Высокий', 'Ультра'];
function gfxInit() { M.gfx = { sel: 0, mode: 0, note: '', rows: clone(GDEF).map(r => Object.assign(r, { orig: r.cur })) }; }
function gfxPresetActive() {
  const pr = M.gfx.rows.filter(r => r.pre);
  for (let p = 0; p < 4; p++) if (pr.every(r => r.cur === r.pre[p])) return p;
  return -1;
}
function gfxPage() {
  const g = M.gfx, pa = gfxPresetActive(), ch = g.rows.filter(r => r.cur !== r.orig).length, s = g.rows[g.sel];
  return page('gfx', 'ГРАФИКА', { sub: 'Пока не нажмёшь «Сохранить», в файлы игры ничего не пишется',
    keys: g.mode ? [K('Esc', 'Выйти без сохранения'), K('S', 'Сохранить', { primary: true })] : [K('Esc', 'Назад'), K('R', 'Сброс'), K('S', 'Сохранить', { primary: true })],
    data: { hw1: 'Видеокарта: AMD Radeon RX 6700 XT (12 ГБ) · Память: 32 ГБ · Монитор: 2560x1440 180 Гц', hw2: 'Процессор: AMD Ryzen 7 5800X3D 8-Core Processor', current: pa >= 0 ? PRESETS[pa] : 'свои настройки', reco: 'Высокий', hwKnown: true,
      presets: PRESETS, presetActive: pa, sel: g.sel, mode: g.mode, changed: ch, note: g.note,
      detail: s.cmd + (s.pre ? '' : ' · личная настройка, пресеты её не меняют'),
      rows: g.rows.map(r => ({ name: r.name, value: r.opts[r.cur], changed: r.cur !== r.orig, load: r.loads[Math.min(r.cur, r.loads.length - 1)] })) } });
}
const gfxSnap = () => pageSnap(gfxPage());

/* ---------- install model ---------- */
const CHK = [
  ['admin', 'права администратора', 'ok', 'права администратора есть'], ['dpi', 'обход DPI', 'ok', 'обход DPI: не нужен'],
  ['space', 'место на диске', 'ok', '312 ГБ свободно · нужно 150'], ['disktype', 'тип диска', 'ok', 'диск SSD ✓'],
  ['github', 'GitHub', 'ok', 'GitHub: быстрый (14.2 МБ/с)'], ['mirror', 'зеркало', 'ok', 'зеркало: быстрое (18.0 МБ/с)'],
  ['moddb', 'ModDB', 'warn', 'ModDB: проверится во время загрузки'], ['coop', 'пакет кооп', 'ok', 'пакет кооп: найден, 61 МБ'],
];
function instInit(variant) {
  M.inst = { root: ROOT, mods: [true, true, true, true], consent: false, resumable: variant === 'resume', fail: variant === 'fail', repairAvail: variant === 'resume' || variant === 'done',
    checks: CHK.map(c => ({ id: c[0], label: c[1], status: 'pending', text: '' })) };
}
function instResolve() {
  const m = M.inst;
  CHK.forEach((c, i) => {
    M.timers.push(setTimeout(() => {
      if (!M.inst || (M.name !== 'install' && M.name !== 'consent')) return;
      let st = c[2], tx = c[3];
      if (m.fail && c[0] === 'space') { st = 'fail'; tx = 'мало места: 82 ГБ свободно · нужно 150 ✗'; }
      if (m.fail && c[0] === 'disktype') { st = 'warn'; tx = 'диск HDD — установка будет долгой !'; }
      Object.assign(m.checks[i], { status: st, text: tx });
      refreshInstall();
    }, 350 * (i + 1) + (i > 3 ? 150 : 0)));
  });
}
function installSnapData() {
  const m = M.inst, pend = m.checks.some(c => c.status === 'pending' && (c.id === 'github' || c.id === 'mirror'));
  const sp = m.checks.some(c => c.status === 'pending' && (c.id === 'space' || c.id === 'disktype'));
  const failSpace = m.fail;
  return { vpn: pend ? { text: 'VPN: проверяю скорость …', tone: 'muted' } : { text: 'VPN: не нужен, всё открывается напрямую', tone: 'ok' }, root: m.root,
    folderLine: m.fail ? { text: 'В папке уже есть файлы (214 шт.) ✗', tone: 'bad' } : (m.resumable ? { text: 'прошлый запуск оборвался — продолжу', tone: 'warn' } : { text: 'Anomaly + G.A.M.M.A.', tone: 'muted' }),
    diskLine: sp ? { text: 'проверяю диск …', tone: 'muted' } : (failSpace ? { text: '82 ГБ свободно · нужно 150 · HDD ! · мало места ✗', tone: 'bad' } : { text: '312 ГБ свободно · нужно 150 · SSD ✓', tone: 'ok' }),
    mods: ['кооп xrRazom 1.5', 'озвучка по группировкам', 'выключить 6 «тарковских» озвучек', 'Discord RPC'].map((n, i) => ({ name: n, on: m.mods[i] })),
    checks: clone(m.checks), repairAvail: m.repairAvail, consent: m.consent, editing: false,
    keys: m.consent ? [K('Esc', 'Назад'), K('Enter', 'Согласен и начать', { primary: true })]
      : [K('Esc', 'В меню')].concat([K('R', 'Проверить снова')], m.repairAvail ? [K('K', 'Починить кооп')] : [], [K('Enter', m.resumable ? 'Продолжить' : 'Начать', { primary: true })]) };
}
function installSnap() {
  const m = M.inst;
  return base({ screen: 'install', locked: true, install: installSnapData(),
    banner: m.resumable && !m.consent ? { text: 'Незаконченная установка: остановилась на «Моды», 08.12 14:05. [Enter] Продолжить', tone: 'warn', key: 'Enter', label: 'Продолжить' } : null });
}
function refreshInstall() { const t = M.cur && M.cur.toast; M.cur = installSnap(); M.cur.toast = t; push(); }

/* ---------- progress model ---------- */
const STAGES = ['Программа установки', 'Настройка', 'Anomaly 1.5.3', 'Репозитории G.A.M.M.A.', 'Моды', 'Проверка Anomaly', 'Уборка архива Anomaly', 'Кооп xrRazom и озвучка', 'Библиотеки Visual C++', 'Ярлык и инструкция'];
const WEIGHTS = [.01, .01, .22, .05, .5, .03, .01, .06, .03, .08];
const MODPOOL = ['312- Gunslinger Guns for Anomaly', 'G.A.M.M.A. UI', 'Beef\'s NVG', 'Anomaly Weapon Pack 2.0', 'Hideout Furniture Reworked', 'Dynamic Anomalies Overhaul', 'Reshade Preset Pack', 'Better Trade Mod', 'Stalker Voice Pack RU', 'Weapon Jam Rework'];
const OPS = ['Загрузка', 'Распаковка', 'Копирование', 'Загрузка'];
function progSnap() {
  const pm = M.pm, f = Math.min(1, pm.f), mode = pm.mode, skip = mode === 'install' ? [] : [0, 2, 5, 6, 8];
  const act = mode === 'install' ? [0, 1, 2, 3, 4, 5, 6, 7, 8, 9] : [1, 3, 4, 7, 9];
  const wsum = act.reduce((s, i) => s + WEIGHTS[i], 0);
  let acc = 0, cur = -1, curFrac = 0;
  act.forEach(i => { const w = WEIGHTS[i] / wsum; if (cur < 0 && f < acc + w) { cur = i; curFrac = (f - acc) / w; } acc += w; });
  if (f >= 1) cur = 99;
  const total = mode === 'install' ? 578 : (mode === 'load' ? 5 : 2);
  const modsDone = cur === 4 ? Math.floor(total * curFrac) : (cur > 4 ? total : 0);
  const stages = STAGES.map((n, i) => {
    let state = skip.indexOf(i) >= 0 ? 'skip' : (i < cur ? 'done' : (i === cur ? 'active' : 'pending'));
    if (cur === 99 && skip.indexOf(i) < 0) state = 'done';
    if (i === 0 && mode === 'install' && state === 'done' && pm.warn) state = 'warn';
    return { name: i === 4 && (cur >= 4) ? 'Моды (' + modsDone + ' / ' + total + ')' : n, state };
  });
  const tms = performance.now() / 4000;
  const items = [], pool = cur === 2 ? ['Anomaly_1.5.3.7z'] : (cur === 3 ? ['Stalker_GAMMA', 'gamma_large_files_v2', 'gamma_walkers'] : (cur === 4 || cur === 7 ? MODPOOL.slice(0, 4) : (cur >= 0 && cur < 99 ? [STAGES[cur]] : [])));
  pool.forEach((nm, k) => { const op = OPS[k % 4]; const p = ((tms + k * 0.27) % 1); items.push({ name: nm, op, pct: k === 3 ? -1 : p, mb: (p * 180).toFixed(1), speed: op === 'Загрузка' ? (12.3 - k * 1.7).toFixed(1) : '' }); });
  const gb = (mode === 'install' ? f * 52 : f * 0.2).toFixed(1);
  const eta = f < 0.03 ? 'осталось: считаю…' : '~осталось ' + (mode === 'install' ? Math.max(1, Math.round((1 - f) * 74)) + ' мин' : Math.max(1, Math.round((1 - f) * 3)) + ' мин');
  const head = { running: 'идёт установка', paused: 'ПАУЗА — [P] продолжить', ratelimit: 'ждём ModDB… продолжу сам', failed: 'остановлено из-за ошибки', done: 'готово' }[pm.phase];
  const title = { install: 'УСТАНОВКА', load: 'ЗАГРУЗКА СБОРКИ', repair: 'ПОЧИНКА КООПА' }[mode] + ' · G.A.M.M.A. 0.9.5 · стабильная';
  const keysBy = { running: [K('Esc', 'Остановить (продолжит с места)'), K('L', 'Последние строки лога'), K('P', 'Пауза')], paused: [K('Esc', 'Остановить'), K('L', 'Последние строки лога'), K('P', 'Продолжить', { primary: true })],
    ratelimit: [K('Esc', 'Остановить'), K('L', 'Лог'), K('Enter', 'Попробовать сейчас', { primary: true })], failed: [K('Esc', 'Выйти'), K('L', 'Лог'), K('Enter', 'Повторить с места', { primary: true })],
    done: [K('Q', 'Выход'), K('I', 'Инструкция'), K('Enter', 'Запустить игру', { primary: true })] }[pm.phase];
  let ok = pm.overlay, okKeys = keysBy;
  if (ok === 'confirmStop') okKeys = [K('Esc', 'Нет'), K('Enter', 'Да', { primary: true })];
  else if (ok === 'rollback') okKeys = [];
  else if (ok === 'ratelimit') okKeys = [K('Esc', 'Остановить'), K('Enter', 'Попробовать сейчас', { primary: true })];
  else if (ok === 'failed') okKeys = [K('Esc', 'Выйти'), K('L', 'Лог'), K('Enter', 'Повторить с места', { primary: true })];
  else if (ok === 'log') okKeys = [K('L', 'Закрыть')];
  const doneLines = [L('На рабочем столе: ярлык «GAMMA Coop» (с зажатым Shift — открывает это окно) и инструкция.'), L('', 'text')];
  if (mode === 'install') doneLines.push(L('скачано 18.4 ГБ за 74 мин · архив Anomaly удалён, свободно +9.6 ГБ', 'muted'));
  doneLines.push(L('Проверка целостности: всё целое — модов 578, файлов 71696, за 1.7 с', 'ok'));
  const wl = Math.max(0, Math.round((pm.wait || 0)));
  return base({ screen: 'progress', locked: true, progress: {
    title, phase: pm.phase, head, stages, items, more: cur === 4 ? 6 : 0, overall: f, count: modsDone + ' / ' + total,
    stats: [{ l: 'скачано', v: gb + ' ГБ' }].concat(pm.phase === 'running' ? [{ l: 'скорость', v: '12.3 МБ/с' }, f < 0.03 ? { l: 'осталось', v: 'считаю…' } : { l: 'осталось', v: eta.replace('~осталось ', '~') }] : []), net: 'сеть: напрямую · сон ПК запрещён', log: 'лог: gamma_coop_20261208-1405.log',
    overlay: ok, confirmText: mode === 'install' ? 'Остановить? Потом можно продолжить с места.' : 'Остановить? Изменённые моды будут возвращены как были.',
    wait: { left: String(Math.floor(wl / 60)).padStart(2, '0') + ':' + String(wl % 60).padStart(2, '0'), frac: 1 - wl / (65 * 60) },
    error: 'GitHub: не удалось скачать Stalker_GAMMA (HTTP 503)\nПроверь интернет или включи VPN и нажми «Повторить с места».\nПрогресс сохранён — установка продолжится с этого места.',
    done: { title: mode === 'install' ? 'Готово. G.A.M.M.A. 0.9.5 стоит в ' + ROOT + '.' : (mode === 'load' ? 'Готово. Сборка применена.' : 'Готово. Кооп починен.'), lines: doneLines },
    logLines: ['14:05:11.201  Старт: ' + mode, '14:05:11.480  Папка: ' + ROOT, '14:05:12.002  Проверки: ok', '14:05:14.918  Репозитории G.A.M.M.A.: Stalker_GAMMA, gamma_large_files_v2', '14:05:20.044  Мод 312- Gunslinger Guns for Anomaly: загрузка',
      '14:05:31.775  Мод 312- Gunslinger Guns for Anomaly: распаковка', '14:05:44.310  Мод G.A.M.M.A. UI: загрузка', '14:05:51.006  Мод G.A.M.M.A. UI: копирование', '14:06:02.553  Мод Beef\'s NVG: загрузка',
      '14:06:10.120  Скорость 12.3 МБ/с', '14:06:21.447  Мод Beef\'s NVG: распаковка', '14:06:30.880  Мод Anomaly Weapon Pack 2.0: загрузка', '14:06:41.009  Мод Anomaly Weapon Pack 2.0: проверка архива',
      '14:06:49.731  Мод Hideout Furniture Reworked: загрузка', '14:06:58.264  Мод Hideout Furniture Reworked: распаковка', '14:07:06.992  Мод Dynamic Anomalies Overhaul: загрузка'],
    keys: okKeys } });
}
function startProgress(mode, o) {
  clearTimers();
  M.pm = Object.assign({ mode, f: 0.004, phase: 'running', overlay: null, wait: 0, prevOverlay: null }, o || {});
  M.name = 'progress';
  M.cur = progSnap(); push();
  M.timers.push(setInterval(() => {
    const pm = M.pm;
    if (M.name !== 'progress') return;
    if (pm.phase === 'running' && pm.overlay !== 'rollback') {
      pm.f += 0.012;
      if (pm.f >= 1) { pm.f = 1; pm.phase = 'done'; pm.overlay = 'done'; }
    } else if (pm.phase === 'ratelimit') {
      pm.wait -= 0.25; if (pm.wait <= 0) { pm.phase = 'running'; if (pm.overlay === 'ratelimit') pm.overlay = null; }
    }
    M.cur = progSnap(); push();
  }, 250));
}

/* ---------- fixtures ---------- */
function fixInstall(v) { return () => { instInit(v); M.name = 'install'; instResolve(); return installSnap(); }; }
function fixProgress(mode, o) { return () => { setTimeout(() => startProgress(mode, o), 0); M.pm = Object.assign({ mode, f: 0.3, phase: 'running', overlay: null, wait: 0 }, o || {}); M.name = 'progress'; return progSnap(); }; }
function fixKeys(fn) { return () => { keysInit(); if (fn) fn(M.keys); return keysSnap(); }; }
function fixGfx(fn) { return () => { gfxInit(); if (fn) fn(M.gfx); return gfxSnap(); }; }
const editSpec = (t, h, l, b, text) => ({ title: t, hint: h, label: l, text: text || '', browse: b, msg: null });
const FOLDER_HINT = 'Введи путь к папке, где лежат GAMMA и ANOMALY, например D:\\GAMES\\STALKER_GAMMA';
const FILE_HINT = 'Введи путь к файлу сборки, например C:\\Users\\Имя\\Downloads\\GAMMA_Coop_build_20261126-1405.zip';
const F = {
  home: () => homeSnap(),
  homeBanner: () => homeSnap({ banner: { text: 'Обновление не закончено — [R] вернуть моды как были', tone: 'bad', key: 'R', label: 'Вернуть как было' } }),
  homeResume: () => homeSnap({ banner: { text: 'Незаконченная установка: остановилась на «Моды», 08.12 14:05. [Enter] Продолжить', tone: 'warn', key: null, label: 'Продолжить', menu: 0 } }),
  homeOk: () => homeSnap({}, { build: BUILD_STATUS.build, sync: { tone: 'ok', text: 'Игра совпадает со сборкой хоста ✓' } }),
  homeNoGame: () => homeSnap({ app: Object.assign(base().app, { root: null, play: { profile: M.play, can: false, why: 'нет ярлыка GAMMA Coop.exe — сначала установи игру' } }) }, { build: null, sync: null }),
  playProfile: () => pageSnap(playProfilePage()),
  homeEmpty: () => homeSnap({ app: Object.assign(base().app, { root: null }) }, { build: null, sync: null }),
  jobFind: () => jobSnap('Ищу файл сборки (Загрузки, LocalSend, рабочий стол, папка установщика)…', 'смотрю папки', 0.6),
  jobIndeterminate: () => jobSnap('Проверяю файл сборки…', 'сверяю моды с твоей игрой', -1),
  rootList: () => pageSnap(page('rootList', 'ПАПКА С ИГРОЙ', { sub: 'Нашёл несколько', sel: 0, lines: [L('Нашёл несколько папок с игрой — выбери нужную:'), L('', 'text')], items: [ROOT, 'E:\\Games\\STALKER_GAMMA_test'],
    keys: [K('Esc', 'Назад'), K('P', 'Другой путь'), K('Enter', 'Эта папка', { primary: true })] })),
  askRoot: () => { M.editCtx = { validate: t => (/ModOrganizer|GAMMA/i.test(t) && t.length > 5 ? null : { text: 'Здесь нет GAMMA\\ModOrganizer.exe и ANOMALY\\bin', tone: 'warn' }), done: () => runJob('Ищу файл сборки…', 'смотрю папки', 1000, () => go('buildList'), 'home'), browse: 'folder' };
    return pageSnap(page('askRoot', 'ПАПКА С ИГРОЙ', { sub: 'Нужен путь', lines: [L('Не нашёл папку с игрой — укажи её сам.', 'warn'), L('', 'text'), L('Нужна папка, внутри которой лежат GAMMA и ANOMALY (например D:\\GAMES\\STALKER_GAMMA).')],
      keys: [K('Esc', 'Назад'), K('P', 'Ввести путь', { primary: true })] }), { edit: editSpec('ПАПКА С ИГРОЙ', FOLDER_HINT, 'Путь:', 'folder') }); },
  buildList: () => pageSnap(buildListPage()), buildListEmpty: () => pageSnap(buildListEmpty()),
  buildPathEdit: () => { M.editCtx = { validate: t => (/\.zip$/i.test(t) ? null : { text: 'Это не файл сборки (или он повреждён)', tone: 'warn' }), done: () => runJob('Проверяю файл сборки…', 'сверяю моды с твоей игрой', 1200, () => go('diff'), 'buildList') };
    return pageSnap(buildListPage(), { edit: editSpec('ФАЙЛ СБОРКИ', FILE_HINT, 'Путь:', 'file', 'C:\\Users\\Player\\Downloads\\build.zip') }); },
  diff: () => pageSnap(diffPage(diffData())),
  diffClean: () => pageSnap(diffPage(diffData({ gamma: { same: true, diff: [], hint: '', canUpdate: true }, remove: [], keys: { has: false, take: false } }))),
  diffNoList: () => pageSnap(diffPage(diffData({ coopProfile: false, keys: { has: true, take: true }, gamma: { same: false, diff: ['Stalker_GAMMA'], hint: 'Базы G.A.M.M.A. этой версии у тебя нет — её придётся качать с GitHub (около 5–6 ГБ), либо попроси друга прислать файл базы.', canUpdate: false } }))),
  same: () => pageSnap(samePage()),
  sameGamma: () => pageSnap(samePage({ same: false, diff: ['Stalker_GAMMA', 'gamma_large_files_v2'], hint: '', canUpdate: true })),
  fullSync: () => pageSnap(fullSyncPage()),
  closeGame: () => pageSnap(closeGamePage()),
  profilePick: () => pageSnap(profPage()),
  jobSave: () => jobSnap('Собираю сборку (файлы игры только читаются)…', 'сжимаю файлы: 400 / 940', 0.43),
  saved: () => pageSnap(savedPage('GAMMA Coop')),
  savedRename: () => { M.editCtx = renameCtx(); return pageSnap(savedPage('GAMMA Coop'), { edit: editSpec('ПЕРЕИМЕНОВАТЬ ПРОФИЛЬ «GAMMA Coop»', 'Латиница, цифры, пробел, . - _ ( ). Mod Organizer должен быть закрыт. Сборка не меняется.', 'Имя:', null, 'GAMMA Coop') }); },
  repairConfirm: () => pageSnap(repairConfirmPage()), repairOffer: () => pageSnap(repairOfferPage()), pending: () => pageSnap(pendingPage()),
  integrityOk: () => pageSnap(integrityPage(false)), integrityBad: () => pageSnap(integrityPage(true)),
  install: fixInstall('new'), installResume: fixInstall('resume'), installFail: fixInstall('fail'),
  installDone: () => { instInit('done'); M.name = 'install'; M.inst.checks.forEach((c, i) => Object.assign(c, { status: CHK[i][2], text: CHK[i][3] })); return installSnap(); },
  installPath: () => { instInit('new'); M.name = 'install'; M.inst.checks.forEach((c, i) => Object.assign(c, { status: CHK[i][2], text: CHK[i][3] })); M.editCtx = installPathCtx(); return Object.assign(installSnap(), { edit: editSpec('ПАПКА', 'Введи полный путь к папке, например D:\\GAMES\\STALKER_GAMMA (без пробелов и русских букв)', 'Папка:', 'folder', ROOT) }); },
  consent: () => { instInit('new'); M.name = 'consent'; M.inst.checks.forEach((c, i) => Object.assign(c, { status: CHK[i][2], text: CHK[i][3] })); M.inst.consent = true; return installSnap(); },
  progRun: fixProgress('install', { f: 0.42 }), progLoad: fixProgress('load', { f: 0.35 }), progRepair: fixProgress('repair', { f: 0.5 }),
  progPaused: fixProgress('install', { f: 0.42, phase: 'paused', warn: true }), progRate: fixProgress('install', { f: 0.31, phase: 'ratelimit', overlay: 'ratelimit', wait: 64 * 60 + 12 }),
  progFailed: fixProgress('install', { f: 0.38, phase: 'failed', overlay: 'failed' }), progDone: fixProgress('install', { f: 1, phase: 'done', overlay: 'done' }), progLoadDone: fixProgress('load', { f: 1, phase: 'done', overlay: 'done' }),
  progConfirmStop: fixProgress('install', { f: 0.42, overlay: 'confirmStop' }), progConfirmStopUpd: fixProgress('load', { f: 0.42, overlay: 'confirmStop' }),
  progRollback: fixProgress('load', { f: 0.42, overlay: 'rollback' }), progLog: fixProgress('install', { f: 0.42, overlay: 'log' }),
  keys: fixKeys(), keysNoHost: fixKeys(m => { m.hasHost = false; m.rows.forEach(r => { r.hostDiff = false; }); }),
  keysCapture: fixKeys(m => { m.capture = 2; }), keysSave: fixKeys(m => { m.rows[1].mine = 'Q'; m.rows[1].changed = true; m.mode = 1; }), keysTake: fixKeys(m => { m.mode = 2; }),
  keysOnlyConf: fixKeys(m => { m.onlyConf = true; m.sel = 1; }),
  gfx: fixGfx(), gfxModal: fixGfx(g => { g.rows[8].cur = 3; g.rows[0].cur = 0; g.mode = 1; }), gfxPreset: fixGfx(g => { g.rows.forEach(r => { if (r.pre) { r.cur = r.pre[1]; r.orig = r.cur; } }); }),
  crashes: () => pageSnap(crashesPage(false)), crashesEmpty: () => pageSnap(crashesPage(true)),
  repairHelper: () => pageSnap(helperPage(false)), repairHelperEmpty: () => pageSnap(helperPage(true)), repairBuildConfirm: () => pageSnap(repairBuildConfirmPage()), repairDone: () => pageSnap(repairDonePage()),
  repairModsEdit: () => { M.editCtx = modsCtx(); return pageSnap(helperPage(true), { edit: editSpec('МОДЫ ДЛЯ ПОЧИНКИ', 'Названия модов точно как в GAMMA\\mods, через точку с запятой ;', 'Моды:', null) }); },
  basePlan: () => pageSnap(basePlanPage()), basePlanWarn: () => pageSnap(basePlanWarn()), baseDone: () => pageSnap(baseDonePage()),
  error: () => pageSnap(errorPage()), info: () => pageSnap(infoPage()), gfxSaved: () => pageSnap(gfxSavedPage()), unknownKind: () => pageSnap(unknownPage()),
};
const GROUPS = [
  ['Главная', [['home', 'Главная (со сравнением)'], ['homeBanner', 'Баннер: обновление не закончено'], ['homeResume', 'Баннер: незаконченная установка'], ['homeOk', 'Игра совпадает'], ['homeEmpty', 'Ничего не загружено'], ['homeNoGame', 'Игры нет (запуск недоступен)'], ['playProfile', 'Профиль для игры']]],
  ['Загрузка сборки', [['jobFind', 'ЖДИ: поиск сборки'], ['jobIndeterminate', 'ЖДИ: без процентов'], ['rootList', 'Несколько папок'], ['askRoot', 'Папка не найдена (диалог)'], ['buildList', 'Список сборок'], ['buildListEmpty', 'Сборок нет'], ['buildPathEdit', 'Свой путь к файлу'],
    ['diff', 'Что изменится (база другая)'], ['diffClean', 'Что изменится (чисто)'], ['diffNoList', 'Что изменится (без списка модов)'], ['same', 'Уже актуально'], ['sameGamma', 'Актуально, но база другая'], ['fullSync', 'Полная синхронизация'], ['closeGame', 'Закрой игру']]],
  ['Сохранение', [['profilePick', 'Выбор профиля'], ['jobSave', 'ЖДИ: сборка'], ['saved', 'Сборка готова'], ['savedRename', 'Переименовать профиль']]],
  ['Починка', [['repairConfirm', 'Починить кооп'], ['repairOffer', 'Файл починки от хоста'], ['pending', 'Обновление не закончено']]],
  ['Целостность', [['integrityOk', 'Всё целое'], ['integrityBad', 'Найдены проблемы']]],
  ['Установка', [['install', 'Шаг 1 (проверки идут)'], ['installDone', 'Шаг 1 (проверки готовы)'], ['installFail', 'Шаг 1 (проблемы)'], ['installResume', 'Шаг 1 (продолжить)'], ['installPath', 'Смена папки'], ['consent', 'Согласие']]],
  ['Прогресс и окна', [['progRun', 'Установка идёт'], ['progLoad', 'Загрузка сборки идёт'], ['progRepair', 'Починка идёт'], ['progPaused', 'Пауза'], ['progRate', 'ModDB просит ждать'], ['progFailed', 'Ошибка'], ['progDone', 'Готово (установка)'], ['progLoadDone', 'Готово (сборка)'],
    ['progConfirmStop', 'Остановить? (установка)'], ['progConfirmStopUpd', 'Остановить? (обновление)'], ['progRollback', 'Откат обновления'], ['progLog', 'Лог']]],
  ['Клавиши / Графика / Вылеты', [['keys', 'Клавиши'], ['keysNoHost', 'Клавиши без хоста'], ['keysOnlyConf', 'Только конфликты'], ['keysCapture', 'Ждём клавишу'], ['keysSave', 'Сохранить?'], ['keysTake', 'Взять клавиши хоста?'],
    ['gfx', 'Графика'], ['gfxPreset', 'Графика: пресет Средний'], ['gfxModal', 'Графика: несохранённое'], ['crashes', 'Вылеты'], ['crashesEmpty', 'Вылетов нет']]],
  ['Для хоста', [['repairHelper', 'Отчёты друзей'], ['repairHelperEmpty', 'Отчётов нет'], ['repairModsEdit', 'Выбрать моды сам'], ['repairBuildConfirm', 'Собрать файл починки'], ['repairDone', 'Файл починки готов'], ['basePlan', 'База G.A.M.M.A.: план'], ['basePlanWarn', 'База G.A.M.M.A.: часть пропущена'], ['baseDone', 'Файл базы готов']]],
  ['Служебные', [['error', 'Ошибка'], ['info', 'Сообщение'], ['gfxSaved', 'Графика сохранена'], ['unknownKind', 'Неизвестный вид (общий шаблон)']]],
];

/* ---------- engine ---------- */
function clearTimers() { M.timers.forEach(t => { clearTimeout(t); clearInterval(t); }); M.timers = []; }
function push() {
  if (!M.cur) return;
  M.cur.app.sim = M.sim;
  window.GC.receive({ t: 'state', s: clone(M.cur) });
}
function go(name) {
  clearTimers(); M.editCtx = null; M.name = name;
  M.cur = F[name]();
  push();
}
function toast(text, tone, secs) {
  M.cur.toast = { text, tone }; push();
  clearTimeout(M.toastT);
  const c = M.cur;
  M.toastT = setTimeout(() => { if (M.cur === c) { c.toast = null; push(); } }, (secs || 4) * 1000);
}
function runJob(title, label, ms, next, back) {
  clearTimers(); M.jobBack = back || 'home'; M.name = 'job';
  const t0 = performance.now(), n = 10;
  M.cur = jobSnap(title, label, 0); push();
  M.timers.push(setInterval(() => {
    const f = Math.min(1, (performance.now() - t0) / ms);
    M.cur.job.pct = f; push();
    if (f >= 1) { clearTimers(); next(); }
  }, ms / n));
}
function openEdit(spec, ctx) { M.cur.edit = spec; M.editCtx = ctx; push(); }
function closeEdit() { M.cur.edit = null; M.editCtx = null; push(); }
function renameCtx() {
  return { validate: t => (/^[A-Za-z0-9 .\-_()]+$/.test(t) ? null : { text: 'Только латиница, цифры, пробел, . - _ ( )', tone: 'warn' }), done: t => { M.profile = t; M.cur = pageSnap(savedPage(t)); M.name = 'saved'; push(); toast('Профиль переименован: ' + t, 'ok'); } };
}
function installPathCtx() {
  return { browse: 'folder', validate: t => (t.length > 4 ? null : { text: 'Нужен полный путь, например D:\\GAMES\\STALKER_GAMMA', tone: 'warn' }), done: t => { M.inst.root = t; go('install'); M.inst.root = t; refreshInstall(); } };
}
function modsCtx() {
  return { validate: t => (t.trim() ? null : { text: 'Впиши хотя бы один мод', tone: 'warn' }), done: () => go('repairBuildConfirm') };
}
function sel(i) {
  const p = M.cur.page;
  if (p && p.kind === 'keys') { const v = keysView(); if (v[i] && !v[i].header) { M.keys.sel = i; M.cur = keysSnap(); } }
  else if (p && p.kind === 'gfx') { M.gfx.sel = i; M.cur = gfxSnap(); }
  else if (p && p.items) p.sel = i;
  else if (p && p.data && p.data.builds) p.sel = i;
  push();
}
function menu(i) {
  if (i === 0) { M.flow = 'install'; go('install'); }
  else if (i === 1) { M.flow = 'load'; runJob('Ищу файл сборки (Загрузки, LocalSend, рабочий стол, папка установщика)…', 'смотрю папки', 1500, () => go('buildList'), 'home'); }
  else if (i === 2) { M.flow = 'save'; runJob('Ищу папку с игрой (там, где лежат GAMMA и ANOMALY)…', 'проверяю диски', 700, () => go('profilePick'), 'home'); }
  else if (i === 3) { M.flow = 'repair'; go('repairConfirm'); }
  else { M.intBad = !M.intBad; runJob('Проверяю целостность модов…', 'сверяю файлы: 31500 / 71696', 1700, () => go(M.intBad ? 'integrityBad' : 'integrityOk'), 'home'); }
}
function afterClose(next, back) {
  go('closeGame'); M.timers.push(setTimeout(next, 3000)); M.closeBack = back;
}
const nav = { P: () => go('playProfile'), K: () => go('keys'), V: () => go('gfx'), L: () => go('crashes'),
  H: () => runJob('Ищу отчёты друзей (GAMMA_Coop_report_….txt)…', 'смотрю папки', 1000, () => go('repairHelper'), 'home'),
  G: () => runJob('Проверяю базу G.A.M.M.A. в твоей игре…', 'считаю версии', 900, () => go('basePlan'), 'home') };

/* per-screen key handlers: return true if handled */
const hubOrder = [1, 2, 3, 4, 0];
const KEY = {
  home(k) {
    const h = M.cur.hub; if (!h) return false;
    const idx = hubOrder.indexOf(h.sel);
    if (k === 'Down' || k === 'Right') { h.sel = hubOrder[(idx + 1) % 5]; push(); return true; }
    if (k === 'Up' || k === 'Left') { h.sel = hubOrder[(idx + 4) % 5]; push(); return true; }
    if (k === 'Enter') { menu(h.sel); return true; }
    if (k === 'P') { go('playProfile'); return true; }
    if (k === 'R' && M.cur.banner && M.cur.banner.key === 'R') { runJob('Возвращаю моды как были…', 'откат из резерва', 1500, () => { go('home'); toast('Моды возвращены как были', 'ok'); }, 'home'); return true; }
    if (k === 'Esc' || k === 'Q') { toast('Выход: в макете окно не закрывается', 'muted'); return true; }
    return false;
  },
  job(k) { if (k === 'Esc') { clearTimers(); go(M.jobBack); return true; } return true; },
  buildList(k) {
    const p = M.cur.page, n = p.data.builds.length;
    if (!n) { if (k === 'R') { runJob('Ищу файл сборки…', 'смотрю папки', 1200, () => go('buildList'), 'buildListEmpty'); return true; } }
    else {
      if (k === 'Down') { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
      if (k === 'Up') { p.sel = Math.max(0, p.sel - 1); push(); return true; }
      if (k === 'Enter') { runJob('Проверяю файл сборки…', 'сверяю моды с твоей игрой', 1200, () => go('diff'), 'buildList'); return true; }
    }
    if (k === 'P') { openEdit(editSpec('ФАЙЛ СБОРКИ', FILE_HINT, 'Путь:', 'file'), { validate: t => (/\.zip$/i.test(t) ? null : { text: 'Это не файл сборки (или он повреждён)', tone: 'warn' }), done: () => runJob('Проверяю файл сборки…', 'сверяю моды с твоей игрой', 1200, () => go('diff'), 'buildList'), browse: 'file' }); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  diff(k) {
    const d = M.cur.page.data;
    if (k === 'P') { d.coopProfile = !d.coopProfile; M.cur.page = diffPage(d); push(); return true; }
    if (k === 'B' && d.keys.has) { d.keys.take = !d.keys.take; M.cur.page = diffPage(d); push(); return true; }
    if (k === 'U' && !d.gamma.same) { if (d.gamma.canUpdate) afterClose(() => startProgress('load'), 'diff'); else go('fullSync'); return true; }
    if (k === 'Enter') { M.flow = 'load'; afterClose(() => startProgress('load'), 'diff'); return true; }
    if (k === 'Esc') { go('buildList'); return true; }
    return false;
  },
  same(k) { if (k === 'U' && M.cur.page.data.gamma && !M.cur.page.data.gamma.same) { afterClose(() => startProgress('load'), 'same'); return true; } if (k === 'Esc') { go('home'); return true; } return false; },
  fullSync(k) { if (k === 'Enter') { afterClose(() => startProgress('load'), 'fullSync'); return true; } if (k === 'Esc') { go('diff'); return true; } return false; },
  closeGame(k) { if (k === 'Esc') { clearTimers(); go(M.closeBack || 'home'); return true; } return true; },
  profilePick(k) {
    const p = M.cur.page;
    if (k === 'Down') { p.sel = Math.min(p.items.length - 1, p.sel + 1); push(); return true; }
    if (k === 'Up') { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if (k === 'Enter') { M.profile = ['G.A.M.M.A', 'GAMMA Coop', 'GAMMA COOP STABLE'][p.sel]; runJob('Собираю сборку (файлы игры только читаются)…', 'сжимаю файлы: 400 / 940', 2000, () => { go('saved'); M.cur = pageSnap(savedPage(M.profile)); push(); }, 'profilePick'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  saved(k) {
    if (k === 'R') { openEdit(editSpec('ПЕРЕИМЕНОВАТЬ ПРОФИЛЬ «' + M.profile + '»', 'Латиница, цифры, пробел, . - _ ( ). Mod Organizer должен быть закрыт. Сборка не меняется.', 'Имя:', null, M.profile), renameCtx()); return true; }
    if (k === 'S') { M.saveToggle = !M.saveToggle; M.saveToggle ? toast('LocalSend открыт, файл уже выбран — выбери друга', 'ok', 6) : toast('LocalSend не найден — поставь его с localsend.org', 'warn', 6); return true; }
    if (k === 'O') { toast('Открыл папку с файлом (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'Enter' || k === 'Esc') { go('home'); return true; }
    return false;
  },
  playProfile(k) {
    const p = M.cur.page, n = p.items.length;
    if (k === 'Down') { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
    if (k === 'Up') { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if (k === 'Enter') { M.play = p.items[p.sel]; go('home'); toast('Профиль для игры: «' + M.play + '»', 'ok'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  repairConfirm(k) { if (k === 'Enter') { afterClose(() => startProgress('repair'), 'repairConfirm'); return true; } if (k === 'Esc') { go('home'); return true; } return false; },
  repairOffer(k) { if (k === 'Enter') { afterClose(() => startProgress('repair'), 'repairOffer'); return true; } if (k === 'S') { toast('Файл починки пропущен', 'muted'); return true; } if (k === 'Esc') { go('home'); return true; } return false; },
  pending(k) {
    if (k === 'Enter' || k === 'R') { runJob('Возвращаю моды как были…', 'откат из резерва', 1500, () => { go('home'); toast('Моды возвращены как были', 'ok'); }, 'pending'); return true; }
    if (k === 'U') { menu(1); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  integrity(k) { if (k === 'O') { toast('Открыл отчёт в папке (в макете — только сообщение)', 'muted'); return true; } if (k === 'Enter' || k === 'Esc') { go('home'); return true; } return false; },
  install(k) {
    const m = M.inst;
    if (m.consent) {
      if (k === 'Enter') { startProgress('install'); return true; }
      if (k === 'Esc') { m.consent = false; M.name = 'install'; refreshInstall(); return true; }
      return true;
    }
    if (k >= '1' && k <= '4') { m.mods[+k - 1] = !m.mods[+k - 1]; refreshInstall(); return true; }
    if (k === 'P') { openEdit(editSpec('ПАПКА', 'Введи полный путь к папке, например D:\\GAMES\\STALKER_GAMMA (без пробелов и русских букв)', 'Папка:', 'folder', m.root), installPathCtx()); return true; }
    if (k === 'R') { const keep = m.mods.slice(), v = m.fail ? 'fail' : (m.resumable ? 'resume' : 'new'); instInit(v); m.mods = keep; M.inst.mods = keep; clearTimers(); instResolve(); refreshInstall(); return true; }
    if (k === 'K' && m.repairAvail) { menu(3); return true; }
    if (k === 'Enter') { m.consent = true; M.name = 'consent'; refreshInstall(); return true; }
    if (k === 'Esc') { go('home'); return true; }
    if (k === 'Q') { toast('Выход: в макете окно не закрывается', 'muted'); return true; }
    return false;
  },
  progress(k) {
    const pm = M.pm;
    if (pm.overlay === 'confirmStop') {
      if (k === 'Esc') { pm.overlay = pm.prevOverlay || null; } else if (k === 'Enter') {
        if (pm.mode === 'install') { clearTimers(); go('home'); toast('Установка остановлена — можно продолжить с места', 'muted'); return true; }
        pm.overlay = 'rollback'; M.cur = progSnap(); push();
        M.timers.push(setTimeout(() => { go('home'); toast('Моды возвращены как были', 'ok'); }, 2200)); return true;
      } else return true;
    } else if (pm.overlay === 'rollback') return true;
    else if (pm.overlay === 'log') { if (k === 'L' || k === 'Esc') pm.overlay = pm.prevOverlay || null; }
    else if (pm.phase === 'done') {
      if (k === 'Enter') { clearTimers(); go('home'); toast('Запуск игры (в макете не работает)', 'muted'); } else if (k === 'I') toast('Инструкция открылась бы на рабочем столе', 'muted'); else { clearTimers(); go('home'); } return true;
    } else if (k === 'L') { pm.prevOverlay = pm.overlay; pm.overlay = 'log'; }
    else if (k === 'Esc') { if (pm.phase === 'failed') { clearTimers(); go('home'); return true; } pm.prevOverlay = pm.overlay; pm.overlay = 'confirmStop'; }
    else if (k === 'P' && (pm.phase === 'running' || pm.phase === 'paused')) pm.phase = pm.phase === 'paused' ? 'running' : 'paused';
    else if (k === 'Enter' && (pm.phase === 'failed' || pm.phase === 'ratelimit')) { pm.phase = 'running'; pm.overlay = null; pm.wait = 0; }
    else return true;
    M.cur = progSnap(); push(); return true;
  },
  keys(k, a) {
    const m = M.keys, v = keysView();
    const move = d => { let i = m.sel + d; while (v[i] && v[i].header) i += d; if (v[i]) m.sel = i; };
    if (m.capture) {
      const row = v[m.sel];
      if (k === 'Esc') m.capture = 0;
      else if (k === 'Del') { row.mine = '—'; row.changed = row.mine !== row.orig; m.capture = 0; }
      else { row.mine = k.length === 1 ? k : ({ Up: '↑', Down: '↓', Left: '←', Right: '→', Enter: 'Enter', Tab: 'Tab', Home: 'Home', End: 'End', PageUp: 'PgUp', PageDown: 'PgDn' }[k] || k); row.changed = row.mine !== row.orig; m.capture = 0; }
      M.cur = keysSnap(); push(); return true;
    }
    if (m.mode === 1) {
      if (k === 'S') { afterClose(() => go('info'), 'keys'); return true; }
      if (k === 'N') { go('home'); return true; }
      if (k === 'Esc') { m.mode = 0; M.cur = keysSnap(); push(); return true; }
      return true;
    }
    if (m.mode === 2) {
      if (k === 'Enter') { m.rows.forEach(r => { if (!r.header && r.mine !== r.host) { r.mine = r.host; r.changed = r.mine !== r.orig; } }); m.mode = 0; M.cur = keysSnap(); push(); return true; }
      if (k === 'Esc') { m.mode = 0; M.cur = keysSnap(); push(); return true; }
      return true;
    }
    const row = v[m.sel];
    if (k !== 'S') m.note = '';
    if (k === 'Down') move(1); else if (k === 'Up') move(-1); else if (k === 'PageDown') move(5); else if (k === 'PageUp') move(-5);
    else if (k === 'Home') { m.sel = 1; } else if (k === 'End') { m.sel = v.length - 1; }
    else if (k === 'Enter') { m.capture = 2; }
    else if (k === 'Del') { row.mine = '—'; row.changed = row.mine !== row.orig; }
    else if (k === 'T' && m.hasHost) { row.mine = row.host; row.changed = row.mine !== row.orig; }
    else if (k === 'A' && m.hasHost) { m.mode = 2; }
    else if (k === 'C') { m.onlyConf = !m.onlyConf; m.sel = 1; }
    else if (k === 'V') { m.showAll = !m.showAll; }
    else if (k === 'S') { if (m.rows.some(r => r.changed)) afterClose(() => go('info'), 'keys'); else { m.note = 'Нечего сохранять — ты ничего не менял'; } }
    else if (k === 'Esc') { if (m.rows.some(r => r.changed)) m.mode = 1; else { go('home'); return true; } }
    else return false;
    if (M.name === 'keys') { M.cur = keysSnap(); push(); }
    return true;
  },
  gfx(k) {
    const g = M.gfx, r = g.rows[g.sel];
    if (g.mode === 1) { if (k === 'S') { afterClose(() => go('gfxSaved'), 'gfx'); return true; } if (k === 'Esc') { go('home'); return true; } g.mode = 0; }
    g.note = '';
    const preset = p => { g.rows.forEach(x => { if (x.pre) x.cur = x.pre[p]; }); };
    if (k === 'Down') g.sel = Math.min(g.rows.length - 1, g.sel + 1); else if (k === 'Up') g.sel = Math.max(0, g.sel - 1);
    else if (k === 'PageDown') g.sel = Math.min(g.rows.length - 1, g.sel + 5); else if (k === 'PageUp') g.sel = Math.max(0, g.sel - 5);
    else if (k === 'Home') g.sel = 0; else if (k === 'End') g.sel = g.rows.length - 1;
    else if (k === 'Left') r.cur = (r.cur + r.opts.length - 1) % r.opts.length; else if (k === 'Right') r.cur = (r.cur + 1) % r.opts.length;
    else if (k >= '1' && k <= '4') preset(+k - 1); else if (k === 'A') preset(2);
    else if (k === 'R') { g.rows.forEach(x => { x.cur = x.orig; }); g.note = 'Вернул значения из файлов'; }
    else if (k === 'S') { if (g.rows.some(x => x.cur !== x.orig)) { afterClose(() => go('gfxSaved'), 'gfx'); return true; } g.note = 'Нечего сохранять'; }
    else if (k === 'Esc') { if (g.rows.some(x => x.cur !== x.orig)) g.mode = 1; else { go('home'); return true; } }
    else return false;
    M.cur = gfxSnap(); push(); return true;
  },
  crashes(k) {
    const p = M.cur.page, n = p.items ? p.items.length : 0;
    if (k === 'Down' && n) { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
    if (k === 'Up' && n) { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if ((k === 'O' || k === 'Enter') && n) { toast('Открыл папку с логом (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  repairHelper(k) {
    const p = M.cur.page, n = p.items ? p.items.length : 0;
    if (k === 'Down' && n) { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
    if (k === 'Up' && n) { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if (k === 'Enter' && n) { go('repairBuildConfirm'); return true; }
    if (k === 'R') { runJob('Ищу отчёты друзей (GAMMA_Coop_report_….txt)…', 'смотрю папки', 900, () => go('repairHelper'), 'home'); return true; }
    if (k === 'P') { openEdit(editSpec('ОТЧЁТ ДРУГА', 'Введи путь к файлу отчёта, например C:\\Users\\Имя\\Downloads\\GAMMA_Coop_report_20261126-1500.txt', 'Путь:', 'file'), { browse: 'file', validate: t => (/\.txt$/i.test(t) ? null : { text: 'Это не отчёт друга (нет списка модов)', tone: 'warn' }), done: () => go('repairBuildConfirm') }); return true; }
    if (k === 'M') { openEdit(editSpec('МОДЫ ДЛЯ ПОЧИНКИ', 'Названия модов точно как в GAMMA\\mods, через точку с запятой ;', 'Моды:', null), modsCtx()); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  repairBuildConfirm(k) {
    if (k === 'Enter') { runJob('Собираю файл починки (файлы игры только читаются)…', 'сжимаю файлы: 400 / 940', 1800, () => go('repairDone'), 'repairBuildConfirm'); return true; }
    if (k === 'Esc') { go('repairHelper'); return true; }
    return false;
  },
  repairDone(k) { if (k === 'O') { toast('Открыл папку с файлом (в макете — только сообщение)', 'muted'); return true; } if (k === 'Enter' || k === 'Esc') { go('home'); return true; } return false; },
  basePlan(k) {
    if (k === 'Enter') { runJob('Собираю файл базы G.A.M.M.A. (файлы игры только читаются, это надолго)…', 'пакую базу G.A.M.M.A.: 3.1 из 5.7 ГБ', 2500, () => go('baseDone'), 'basePlan'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  baseDone(k) { return KEY.repairDone(k); },
  generic(k) {
    const p = M.cur.page, n = p && p.items ? p.items.length : 0;
    if (k === 'Down' && n) { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
    if (k === 'Up' && n) { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if (p && p.kind === 'askRoot' && k === 'P') { go('askRoot'); return true; }
    if (p && p.kind === 'rootList' && k === 'Enter') { runJob('Ищу файл сборки…', 'смотрю папки', 1000, () => go('buildList'), 'home'); return true; }
    if (k === 'Enter' || k === 'Esc') { go('home'); return true; }
    return false;
  },
};
const KEY_BY_KIND = { playProfile: 'playProfile', buildList: 'buildList', diff: 'diff', same: 'same', fullSync: 'fullSync', closeGame: 'closeGame', profilePick: 'profilePick', saved: 'saved', repairConfirm: 'repairConfirm', repairOffer: 'repairOffer', pending: 'pending',
  integrity: 'integrity', keys: 'keys', gfx: 'gfx', crashes: 'crashes', repairHelper: 'repairHelper', repairBuildConfirm: 'repairBuildConfirm', repairDone: 'repairDone', basePlan: 'basePlan', baseDone: 'baseDone',
  rootList: 'generic', askRoot: 'generic', error: 'generic', info: 'generic', mystery: 'generic' };

function onAction(a) {
  if (a.a === 'ready') { go((location.hash || '').slice(1) in F ? location.hash.slice(1) : 'home'); return; }
  if (!M.cur) return;
  if (M.cur.edit) {
    const e = M.cur.edit, ctx = M.editCtx || { validate: t => (t.trim() ? null : { text: 'Впиши значение', tone: 'warn' }), done: () => toast('Принято (в макете дальше ничего не происходит)', 'ok'), browse: e.browse };
    if (a.a === 'editCancel') { const wasAsk = M.name === 'askRoot'; closeEdit(); if (wasAsk) { /* stay on the page */ } return; }
    if (a.a === 'paste') { e.text = e.browse === 'file' ? 'C:\\Users\\Player\\Downloads\\GAMMA_Coop_build_20261126-1405.zip' : (e.browse === 'folder' ? ROOT : 'Gunslinger Guns for Anomaly; G.A.M.M.A. UI'); e.msg = null; push(); return; }
    if (a.a === 'browse') { const path = e.browse === 'file' ? 'C:\\Users\\Player\\Downloads\\GAMMA_Coop_build_20261126-1405.zip' : ROOT; setTimeout(() => window.GC.receive({ t: 'browse', path }), 300); return; }
    if (a.a === 'edit') {
      const text = (a.text || '').trim(), err = ctx.validate(text);
      if (err) { e.msg = err; push(); return; }
      closeEdit(); ctx.done(text);
    }
    return;
  }
  if (a.a === 'select') { sel(a.i); return; }
  if (a.a === 'menu') { if (!M.cur.locked) menu(a.i); return; }
  if (a.a !== 'key') return;
  const k = a.k;
  if (k === 'F5') { if (!M.cur.locked && M.cur.app.play.can) toast('Запускаю G.A.M.M.A. — это окно закроется', 'ok'); return; }
  if (!a.nav) {
    let h = false;
    if (M.cur.job) h = KEY.job(k);
    else if (M.cur.screen === 'progress') h = KEY.progress(k);
    else if (M.cur.screen === 'install') h = KEY.install(k);
    else if (M.cur.page) h = (KEY[KEY_BY_KIND[M.cur.page.kind] || 'generic'] || KEY.generic)(k, a);
    else h = KEY.home(k);
    if (h) return;
  }
  if (M.cur.locked) return;
  if (a.nav) { if (nav[k]) nav[k](); else if (k === 'Esc') go('home'); return; }
  if (!M.cur.page) {
    if (nav[k]) { nav[k](); return; }
    if (k >= '1' && k <= '5') { menu(+k - 1); return; }
  }
  if (k === 'Esc') go('home');
}
window.GCMock = { onAction, F, go, state: M };

/* ---------- fake window frame + panel ---------- */
const css = document.createElement('style');
css.textContent = `
body.mock { background: #050605; }
.mk-stage { position: fixed; inset: 0; overflow: hidden; background: radial-gradient(900px 600px at 50% 40%, #0b0e0a, #050605); }
.mk-win { position: absolute; left: 50%; top: calc(50% - 24px); width: 1180px; height: 760px; transform: translate(-50%, -50%) scale(var(--s, 1)); background: var(--bg); border: 1px solid #2a3325; box-shadow: 0 30px 80px rgba(0,0,0,.7), 0 0 0 1px #000; display: flex; flex-direction: column; overflow: hidden; }
.mk-full .mk-win { left: 0; top: 0; width: 100vw; height: 100vh; transform: none; border: 0; box-shadow: none; }
.mk-bar { flex: none; height: 32px; display: flex; align-items: center; gap: 10px; padding-left: 12px; background: #0d110b; border-bottom: 1px solid var(--line); font: 13px var(--f-ui); color: var(--muted); user-select: none; }
.mk-bar .tt { flex: 1; }
.mk-bar .wb { width: 46px; height: 32px; display: grid; place-items: center; color: var(--muted); font-size: 15px; }
.mk-bar .wb:hover { background: #1a2116; color: var(--text); } .mk-bar .wb.x:hover { background: #c42b1c; color: #fff; }
.mk-body { flex: 1; min-height: 0; position: relative; }
.mk-body > .app { height: 100%; }
.mk-fab { position: fixed; right: 16px; bottom: 16px; z-index: 1000; }
.mk-drawer { position: fixed; right: 0; top: 0; bottom: 0; width: 330px; z-index: 999; background: #0c100a; border-left: 1px solid var(--line-strong); display: flex; flex-direction: column; transform: translateX(100%); transition: transform .2s; box-shadow: -20px 0 50px rgba(0,0,0,.5); }
.mk-drawer.open { transform: none; }
.mk-drawer h2 { margin: 0; padding: 16px 18px 8px; font: 600 14px var(--f-head); letter-spacing: .14em; text-transform: uppercase; color: var(--acc); }
.mk-opts { padding: 6px 18px 12px; border-bottom: 1px solid var(--line); display: flex; flex-direction: column; gap: 10px; }
.mk-list { flex: 1; overflow: auto; padding: 4px 0 70px; }
.mk-list .gl { padding: 12px 18px 5px; font: 600 11px var(--f-head); letter-spacing: .14em; text-transform: uppercase; color: var(--dim); }
.mk-list button { display: block; width: 100%; text-align: left; border: 0; border-left: 3px solid transparent; background: none; padding: 5px 18px; color: var(--text); font: 13px var(--f-ui); cursor: pointer; }
.mk-list button:hover { background: var(--acc-soft); color: var(--acc); }
.mk-list button.on { border-left-color: var(--acc); color: var(--acc); }
`;
document.head.appendChild(css);
document.body.classList.add('mock');
const app = document.getElementById('app');
const stage = document.createElement('div'); stage.className = 'mk-stage';
const win = document.createElement('div'); win.className = 'mk-win';
win.innerHTML = '<div class="mk-bar"><span class="tf-tiny"></span><span class="tt">G.A.M.M.A. Coop — Alpha 2</span><span class="wb">–</span><span class="wb">□</span><span class="wb x">×</span></div><div class="mk-body"></div>';
stage.appendChild(win); document.body.insertBefore(stage, app);
win.querySelector('.mk-body').appendChild(app);
{
  const p = (r, a) => (r * Math.cos(a * Math.PI / 180)).toFixed(2) + ',' + (-r * Math.sin(a * Math.PI / 180)).toFixed(2); let d = '';
  [90, 210, 330].forEach(c => { d += 'M' + p(100, c - 30) + ' A100 100 0 0 0 ' + p(100, c + 30) + ' L' + p(30, c + 30) + ' A30 30 0 0 1 ' + p(30, c - 30) + ' Z '; });
  win.querySelector('.tf-tiny').innerHTML = '<svg viewBox="-100 -100 200 200" width="16" height="16" style="display:block"><path d="' + d + '" fill="#86e06c"/><circle r="20" fill="#86e06c"/></svg>';
}
function fit() {
  const s = Math.min(1, (innerWidth - 24) / 1180, (innerHeight - 76) / 760);
  win.style.setProperty('--s', s.toFixed(4));
  stage.classList.toggle('mk-full', !M.win);
}
addEventListener('resize', fit); fit();

const fab = document.createElement('button'); fab.className = 'btn mk-fab'; fab.textContent = 'Экраны макета'; document.body.appendChild(fab);
const dr = document.createElement('div'); dr.className = 'mk-drawer';
dr.innerHTML = '<h2>Экраны макета</h2><div class="mk-opts"><button class="sw on" id="mk-sim"><i></i><span>Режим имитации</span></button><button class="sw on" id="mk-win"><i></i><span>Окно 1180×760 (иначе — во всю страницу)</span></button></div><div class="mk-list"></div>';
document.body.appendChild(dr);
const list = dr.querySelector('.mk-list');
GROUPS.forEach(g => {
  list.insertAdjacentHTML('beforeend', '<div class="gl">' + g[0] + '</div>');
  g[1].forEach(f => { const b = document.createElement('button'); b.textContent = f[1]; b.dataset.fx = f[0]; list.appendChild(b); });
});
list.addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; go(b.dataset.fx); list.querySelectorAll('button').forEach(x => x.classList.toggle('on', x === b)); });
fab.addEventListener('click', () => dr.classList.toggle('open'));
dr.querySelector('#mk-sim').addEventListener('click', e => { M.sim = !M.sim; e.currentTarget.classList.toggle('on', M.sim); e.currentTarget.classList.toggle('off', !M.sim); push(); });
dr.querySelector('#mk-win').addEventListener('click', e => { M.win = !M.win; e.currentTarget.classList.toggle('on', M.win); e.currentTarget.classList.toggle('off', !M.win); fit(); });

/* self test: open index.html#selftest - every fixture is rendered, errors are listed in <pre id="selftest"> */
if (location.hash === '#selftest') {
  addEventListener('load', () => {
    const out = [], names = Object.keys(F), inP = new Set();
    GROUPS.forEach(g => g[1].forEach(f => inP.add(f[0])));
    names.forEach(n => { if (!inP.has(n)) out.push('NOT IN PANEL: ' + n); });
    inP.forEach(n => { if (!F[n]) out.push('NO FIXTURE: ' + n); });
    names.forEach(n => {
      try { go(n); const c = document.getElementById('content'), txt = (c.textContent || '').trim(); const lay = document.getElementById('layer').children.length; if (!txt && !lay) out.push('EMPTY: ' + n); clearTimers(); }
      catch (e) { out.push('ERR ' + n + ': ' + e.message); }
    });
    clearTimers();
    const pre = document.createElement('pre'); pre.id = 'selftest'; pre.textContent = 'SELFTEST fixtures=' + names.length + ' problems=' + out.length + '\n' + out.join('\n'); document.body.appendChild(pre);
  });
}
})();
