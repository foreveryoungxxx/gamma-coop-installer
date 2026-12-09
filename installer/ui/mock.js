/* G.A.M.M.A. Coop - mock backend for the HTML mockup: fixtures, transitions, fake progress, "Экраны макета" panel, fake window frame.
   Active only when there is no WebView2 host. */
(function () {
'use strict';
if (window.chrome && window.chrome.webview) return;

const clone = o => JSON.parse(JSON.stringify(o));
const L = (t, c) => ({ t, c: c || 'text' });
const ROOT = 'D:\\GAMES\\STALKER_GAMMA';
const OFFICIAL = 'github.com/foreveryoungxxx/gamma-coop-installer';
const M = { sim: true, win: true, cur: null, name: null, timers: [], editCtx: null, flow: 'load', intBad: false, saveToggle: false, profile: 'GAMMA Coop', play: 'GAMMA Coop', toastT: null, nick: 'Stalker', inst: null, keys: null, gfx: null, pm: null, jobBack: 'home' };

/* ---------- snapshot helpers ---------- */
function base(o) {
  return Object.assign({
    app: { version: 'Alpha 2', gamma: '0.9.5', xr: '1.5', sim: M.sim, official: OFFICIAL, play: { profile: M.play, can: true, why: '' }, root: ROOT, build: { id: '3fa91c07be42' }, radmin: { state: 'on', ip: '26.10.20.30', gui: true } },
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
  lines: [L('Выбери профиль MO2, с которым игру открывают кнопка «Запустить G.A.M.M.A.» и ярлык «G.A.M.M.A. Coop».')], items: ['G.A.M.M.A', 'GAMMA Coop', 'GAMMA COOP STABLE'],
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
const SAVED_WARN = 'Отправь этот файл друзьям (например через LocalSend). У них: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [2] Загрузить сборку (или просто запуск ярлыка — он сам предложит обновиться).';
const savedPage = (prof) => page('saved', 'СБОРКА ГОТОВА', { sub: 'Файл лежит на рабочем столе',
  lines: [L('✓ Файл сборки сохранён', 'ok'), L('C:\\Users\\Player\\Desktop\\GAMMA_Coop_build_20261126-1405.zip', 'accent'), L('', 'text'), L(SAVED_WARN, 'warn')],
  data: { path: 'C:\\Users\\Player\\Desktop\\GAMMA_Coop_build_20261126-1405.zip', profile: prof, sizeMb: '204.8', files: 8317, id: '3fa91c07be42', hasFiles: true, mods: MODS5 },
  keys: [K('O', 'Показать в папке'), K('R', 'Переименовать профиль'), K('Enter', 'В меню'), K('S', 'Отправить через LocalSend', { primary: true })] });
const intData = bad => ({ ok: !bad, stats: 'модов 578, файлов 71696, за 1.7 с', how: 'сверка со списком файлов хоста (сборка 3fa91c07be42)',
  bad: bad ? [{ name: '312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team', what: 'нет файлов: 3, другие: 1 из 940', example: 'gamedata/configs/items/weapons/groza_new_sounds.ltx (нет файла)' },
    { name: 'G.A.M.M.A. UI', what: 'содержимое другое: 2 из 310', example: 'gamedata/configs/ui/ui_custom_msgs.xml (содержимое другое)' }] : [],
  askHost: 'Попроси хоста: Сохранить моды для починки → 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI',
  copyPath: bad ? 'C:\\Users\\Player\\Downloads\\GAMMA_Coop_report_20261126-1500.txt' : '', reportPath: '',
  extras: 0, extraList: [], extraMore: 0, needHost: !!bad, moved: '' });
const EXTRA_LIST = ['3DSS Ultimate Light Fixes\\gamedata\\configs\\mod_system_z_3dss_utlf_configs.ltx', '312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team\\gamedata\\configs\\mod_system_z_test.ltx'];
const intExtrasData = self => Object.assign(intData(true), {
  bad: self ? [{ name: '3DSS Ultimate Light Fixes', what: 'лишние файлы настроек: 1', example: '' }]
    : [{ name: '3DSS Ultimate Light Fixes', what: 'лишние файлы настроек: 1', example: '' },
      { name: '312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team', what: 'нет файлов: 3, другой размер: 1, лишние файлы настроек: 1', example: 'gamedata/configs/items/weapons/groza_new_sounds.ltx (нет файла)' }],
  askHost: self ? '' : 'Попроси хоста: Сохранить моды для починки → 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team',
  extras: self ? 1 : 2, extraList: self ? EXTRA_LIST.slice(0, 1) : EXTRA_LIST.slice(), extraMore: 0, needHost: !self, primary: 'X' });
const integrityExtrasPage = self => page('integrity', 'ЦЕЛОСТНОСТЬ МОДОВ', { sub: 'Есть что чинить', data: intExtrasData(self),
  lines: [L(self ? '✗ Найдены проблемы в модах: 1' : '✗ Найдены проблемы в модах: 2', 'bad'), L('Лишних файлов настроек: ' + (self ? 1 : 2) + ' — из-за них xrRazom не пускает в игру. Кнопка [X] перенесёт их в GAMMA Coop\\removed_extras (не удаляя).', 'warn')].concat(self ? [L('Хост не нужен: это чинится кнопкой [X] у тебя, потом я проверю моды ещё раз.', 'ok')] : []),
  keys: [K('O', 'Показать отчёт'), K('Enter', 'В меню'), K('X', 'Убрать лишние файлы настроек', { primary: true })] });
const extrasConfirmPage = () => page('extrasConfirm', 'ЛИШНИЕ ФАЙЛЫ НАСТРОЕК', { sub: 'Лишние файлы настроек', data: { count: 2, list: EXTRA_LIST.slice(), more: 0 },
  lines: [L('Перенесу 2 лишних файла настроек в GAMMA Coop\\removed_extras (не удаляю — можно вернуть руками), потом проверю моды снова.')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Убрать', { primary: true })] });
const integrityAfterXPage = () => page('integrity', 'ЦЕЛОСТНОСТЬ МОДОВ', { sub: 'Всё на месте', data: Object.assign(intData(false), { moved: 'Перенесено 2 файла в D:\\GAMES\\STALKER_GAMMA\\GAMMA Coop\\removed_extras\\20261209-1530' }),
  lines: [L('✓ Всё целое — не нашёл ни пропавших, ни изменённых файлов', 'ok'), L('Перенесено 2 файла в D:\\GAMES\\STALKER_GAMMA\\GAMMA Coop\\removed_extras\\20261209-1530', 'ok')],
  keys: [K('Enter', 'В меню', { primary: true })] });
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
const repairOfferLightPage = () => page('repairOffer', 'ФАЙЛ ПОЧИНКИ ОТ ХОСТА', { sub: 'Хост прислал файл с модами',
  lines: [L('Нашёл файл починки: 26.11.2026 15:10 · с HOST-PC · Загрузки · 2150.4 МБ'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_repair_20261126-1510.zip', 'muted'),
    L('Моды (64): 312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team, G.A.M.M.A. UI, …', 'accent'), L('', 'text'),
    L('Заменю 5886 файлов в 64 модах (остальные файлы модов не трогаю), уберу 1 лишний файл настроек; старые файлы — в GAMMA Coop\\backup, лишние — в GAMMA Coop\\removed_extras.', 'muted')],
  keys: [K('Esc', 'Назад'), K('S', 'Пропустить'), K('Enter', 'Применить файл починки', { primary: true })] });
const pendingPage = () => page('pending', 'ОБНОВЛЕНИЕ НЕ ЗАКОНЧЕНО', { sub: 'Прошлый запуск оборвался',
  lines: [L('Прошлое обновление G.A.M.M.A. оборвалось (2026-11-26 14:12): часть модов может остаться наполовину заменённой — игра тогда вылетает с ошибкой вроде «Can\'t find include file».', 'warn'), L('', 'text'),
    L('Старые моды лежат в резерве (D:\\GAMES\\STALKER_GAMMA\\GAMMA Coop\\backup\\20261126-1412) — верну их как были. Это безопасно.'), L('', 'text'),
    L('Или продолжить обновление с места (файл сборки GAMMA_Coop_build_20261126-1405.zip): [U] — откроется обычный экран загрузки сборки, там снова [U].', 'muted')],
  keys: [K('Esc', 'В меню'), K('U', 'Продолжить'), K('Enter', 'Вернуть как было (рекомендую)', { primary: true })] });
const errorPage = () => page('error', 'Файл сборки не открывается', { sub: 'Ничего не поменялось',
  lines: [L('C:\\Users\\Player\\Downloads\\build.zip — это не файл сборки или он повреждён.', 'bad'), L('', 'text'), L('Ничего не изменено.')], keys: [K('Enter', 'В меню', { primary: true })] });
const infoPage = () => page('info', 'КЛАВИШИ СОХРАНЕНЫ', { sub: 'Готово', lines: [L('Клавиши записаны в файлы игры. Старые версии лежат в резерве (GAMMA Coop\\backup).', 'ok')], keys: [K('Enter', 'В меню', { primary: true })] });
const reinstallConfirmPage = () => page('info', 'ИГРА УЖЕ УСТАНОВЛЕНА', { sub: 'Переустановка не нужна, чтобы играть',
  lines: [L('Игра уже установлена в ' + ROOT + '. Переустановка заново проверит все ~437 модов на ModDB (долго, ModDB может временно ограничить). Для игры просто нажми «Запустить G.A.M.M.A.». Всё равно переустановить?', 'warn')],
  keys: [K('Enter', 'Не переустанавливать', { primary: true }), K('F5', 'Запустить G.A.M.M.A.'), K('Y', 'Всё равно переустановить')] });
const stuckLoadPage = () => page('info', 'УСТАНОВКА НЕ ЗАКОНЧЕНА', { sub: 'Загрузить сборку всё равно?',
  lines: [L('Установка не закончена: не прошла проверка файлов Anomaly. Загрузка сборки сама вернёт bin и gamedata и проверит их.', 'warn')],
  keys: [K('Enter', 'Загрузить сборку всё равно', { primary: true }), K('1', 'Сначала доустановить'), K('Esc', 'Назад')] });
const gfxSavedPage = () => page('info', 'ГРАФИКА СОХРАНЕНА', { sub: 'Готово', lines: [L('Настройки графики записаны в файлы игры.', 'ok')], keys: [K('Enter', 'В меню', { primary: true })] });
const unknownPage = () => page('mystery', 'НОВЫЙ ЭКРАН', { sub: 'Такого вида в макете нет — рисуется общим шаблоном',
  lines: [L('Этот экран ещё не получил своего оформления.', 'muted'), L('', 'text'), L('Но заголовок, строки с цветами, список и кнопки работают.', 'text'), L('C:\\Users\\Player\\Downloads', 'accent'), L('Предупреждение в тоне warn.', 'warn')],
  items: ['Первый пункт списка', 'Второй пункт списка', 'Третий пункт списка'], sel: 1, detail: ['Подробности выбранного пункта', 'Ещё одна строка подробностей'],
  keys: [K('Esc', 'Назад'), K('U', 'Дополнительно'), K('Enter', 'Выбрать', { primary: true })] });
/* screenshots and logs (features A) */
const svgThumb = (i, label) => {
  const hs = [[110, 40], [260, 20], [200, 30], [30, 20], [150, 40], [300, 30], [60, 25], [220, 35], [90, 30]][i % 9];
  const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="640" height="360"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="hsl(' + hs[0] + ',45%,' + hs[1] + '%)"/><stop offset="1" stop-color="hsl(' + (hs[0] + 40) + ',55%,' + (hs[1] + 28) + '%)"/></linearGradient></defs><rect width="640" height="360" fill="url(#g)"/><text x="24" y="200" font-family="Segoe UI,Arial" font-size="34" font-weight="700" fill="#fff">' + label + '</text></svg>';
  return 'data:image/svg+xml;utf8,' + encodeURIComponent(svg);
};
const SHOT_NAMES = ['Кордон, утро', 'Свалка, вечер', 'Тёмная долина', 'Янтарь', 'Агропром', 'Росток', 'Радар', 'Припять', 'Старая запись'];
const shotsPage = empty => {
  const fl = empty ? [] : SHOT_NAMES.map((n, i) => ({ name: 'ss_player_' + (20 - i) + '.' + (i === 8 ? 'dds' : (i % 2 ? 'jpg' : 'png')), when: '09.12.2026 ' + (21 - i) + ':3' + (i % 10), size: (i % 3 ? (180 + i * 37) + ' КБ' : (1 + i / 10).toFixed(1).replace('.', ',') + ' МБ'), img: i !== 8, src: svgThumb(i, n) }));
  return page('shots', 'СКРИНШОТЫ', { sub: 'Скриншоты игры (клавиша F12)', sel: 2, items: empty ? null : fl.map(f => f.when + '  ' + f.name),
    lines: empty ? [L('Скриншотов пока нет. В игре скриншот — клавиша F12, они появятся здесь.')] : [],
    data: { dir: ROOT + '\\ANOMALY\\appdata\\screenshots', base: 'https://shots.gammacoop.example/', files: fl },
    keys: empty ? [K('Esc', 'Назад'), K('O', 'Открыть папку')] : [K('Esc', 'Назад'), K('C', 'Копировать картинку'), K('F', 'Показать в папке'), K('O', 'Открыть папку'), K('Enter', 'Открыть', { primary: true })] });
};
const LOGS = [['Игра', 'xraylog_dx11.log', '09.12.2026 21:30', '1,2 МБ'], ['Лаунчер', 'launcher.log', '09.12.2026 21:28', '48 КБ'], ['Лаунчер', 'net.log', '09.12.2026 21:27', '6 КБ'],
  ['Вылеты', 'xray_crash.log', '09.12.2026 20:15', '9 КБ'], ['Установщик', 'gamma_coop_20261209-210001.log', '09.12.2026 21:00', '23 КБ'], ['Установщик', 'gamma_coop_20261208-193000.log', '08.12.2026 19:30', '71 КБ']];
const logText = i => { let t = ''; for (let n = 1; n <= 320; n++) t += '21:' + String(Math.floor(n / 6)).padStart(2, '0') + ':' + String(n % 60).padStart(2, '0') + '  ' + LOGS[i][1] + ': строка ' + n + (n % 41 === 0 ? ' — ВНИМАНИЕ: не нашёл текстуру, взял запасную' : ', всё в порядке') + '\n'; return t; };
const logsPage = (sel, empty) => {
  const items = LOGS.map(l => ({ name: l[1], group: l[0], when: l[2], size: l[3], path: ROOT + '\\' + l[1] }));
  const v = items[sel];
  return page('logs', 'ЛОГИ', { sub: 'Журналы установщика, лаунчера и игры', sel, items: items.map(m => m.when.slice(0, 5) + '  [' + m.group + '] ' + m.name + '  ' + m.size),
    lines: empty ? [L('Журналов пока нет.')] : [], detail: [],
    data: empty ? { items: [], view: null } : { items, view: { name: v.name, path: v.path, group: v.group, size: v.size, text: logText(sel), truncated: sel === 0 } },
    keys: [K('Esc', 'Назад'), K('C', 'Копировать'), K('O', 'Открыть папку'), K('Enter', 'Открыть', { primary: true })] });
};
/* my characters (alpha 4) */
const CHARS = [
  { name: 'katana_psych', unnamed: false, count: '5 сейвов', last: '09.12.2026 21:25', partners: 'foreveryoung', saves: [['Быстрое 5', '09.12.2026 21:25', 'foreveryoung'], ['Быстрое 4', '09.12.2026 19:30', 'foreveryoung'], ['Автосохранение', '09.12.2026 18:40', ''], ['Сон', '08.12.2026 22:10', 'foreveryoung и ещё 1'], ['Временное (DAO)', '07.12.2026 12:00', '']] },
  { name: 'Волк', unnamed: false, count: '2 сейва', last: '09.12.2026 20:30', partners: 'Лис и ещё 1', saves: [['Автосохранение', '09.12.2026 20:30', 'Лис и ещё 1'], ['Быстрое', '08.12.2026 15:00', '']] },
  { name: 'Тихий', unnamed: false, count: '1 сейв', last: '08.12.2026 09:15', partners: '', saves: [['У костра', '08.12.2026 09:15', '']] },
  { name: 'Без имени', unnamed: true, count: '2 сейва', last: '06.12.2026 23:50', partners: '', saves: [['111', '06.12.2026 23:50', ''], ['dooxoti', '05.12.2026 17:05', '']] },
];
const CH_HINT = 'Сейвы общие для всех профилей Mod Organizer', CH_FRIEND = 'В коопе мир и сейвы хранятся у хоста — здесь только твои одиночные сейвы';
const CH_MSG = { nogame: 'Сначала установи игру', empty: 'Сейвов пока нет — они появятся после первой игры', loading: 'Читаю сейвы…' };
const charsPage = (o) => {
  o = Object.assign({ sel: 0, open: null, state: 'list', friend: false }, o || {});
  const list = o.state === 'list';
  const cl = list ? CHARS.map((c, i) => ({ name: c.name, unnamed: c.unnamed, count: c.count, last: c.last, partners: c.partners, thumb: i === 3 ? null : svgThumb(i + 3, c.name), open: o.open === c.name, saves: c.saves.map(x => ({ kind: x[0], when: x[1], partners: x[2] })) })) : [];
  return page('chars', 'МОИ ПЕРСОНАЖИ', { sub: 'Сейвы из папки игры', sel: o.sel, items: list ? CHARS.map(c => c.name + '  ·  ' + c.count + '  ·  ' + c.last) : null,
    lines: [L(CH_HINT, 'muted')].concat(o.friend ? [L(CH_FRIEND, 'warn')] : [], list ? [] : [L(CH_MSG[o.state])]),
    data: { state: o.state, msg: list ? null : CH_MSG[o.state], hint: CH_HINT, friend: o.friend, friendHint: CH_FRIEND, dir: ROOT + '\\ANOMALY\\appdata\\savedgames', chars: cl },
    keys: list ? [K('Esc', 'Назад'), K('O', 'Открыть папку'), K('B', 'Резервная копия'), K('Del', 'Удалить…', { danger: true }), K('R', 'Обновить'), K('Enter', 'Сейвы', { primary: true })]
      : (o.state === 'nogame' ? [K('Esc', 'Назад')] : [K('Esc', 'Назад'), K('R', 'Обновить')]) });
};
const charsDelText = 'Удалить персонажа «katana_psych»: 5 сейвов (14 файлов)? Сначала сделаю резервную копию, потом файлы уйдут в Корзину.';
/* add a mod (features C) */
const AM_ARCH = [['Weapon Pack v2.1.zip', '38,4 МБ', '09.12.2026 21:14', 'zip'], ['Better Trade.zip', '412 КБ', '09.12.2026 18:02', 'zip'], ['Outfits Retexture 1.4.7z', '210,7 МБ', '08.12.2026 22:40', '7z'], ['HUD tweaks.rar', '3,1 МБ', '05.12.2026 11:20', 'rar']];
const amPick = empty => page('addModPick', 'ДОБАВИТЬ МОД', { sub: 'Архив мода: из «Загрузок» или свой файл', sel: 0,
  lines: [L('Мод встанет в профиль «' + M.play + '»   ([P] сменить профиль)', 'muted'), L('', 'text'), L(empty ? 'В «Загрузках» нет архивов модов (.zip .7z .rar) — выбери файл или папку с модом сам.' : 'Новые архивы из «Загрузок» — выбери нужный:')],
  items: empty ? null : AM_ARCH.map(a => a[0] + ' · ' + a[1] + ' · ' + a[2]),
  data: { profile: M.play, dir: 'C:\\Users\\Player\\Downloads', archives: empty ? [] : AM_ARCH.map(a => ({ name: a[0], size: a[1], when: a[2], ext: a[3] })) },
  keys: empty ? [K('Esc', 'Назад'), K('O', 'Выбрать файл…', { primary: true }), K('D', 'Найти на ModDB')] : [K('Esc', 'Назад'), K('O', 'Выбрать файл…'), K('D', 'Найти на ModDB'), K('Enter', 'Этот архив', { primary: true })] });
const AM_ROOTS = [['Main', 214, '38,1 МБ'], ['Optional/Alt textures', 96, '212,4 МБ'], ['Patch 2.1.1', 3, '12 КБ']];
const amChoose = () => page('addModChoose', 'ДОБАВИТЬ МОД — КАКОЙ ВАРИАНТ', { sub: 'В архиве несколько вариантов', sel: 0,
  lines: [L('Мод встанет в профиль «' + M.play + '»   ([P] сменить профиль)', 'muted'), L('', 'text'), L('В архиве несколько вариантов — выбери нужный (часто «Main» / «Base» сначала, патчи потом отдельно)')],
  items: AM_ROOTS.map(r => r[0] + ' · файлов ' + r[1] + ' · ' + r[2]), data: { profile: M.play, roots: AM_ROOTS.map(r => ({ rel: r[0], files: r[1], size: r[2], wrap: false })) },
  keys: [K('Esc', 'Назад'), K('Enter', 'Этот вариант', { primary: true })] });
const AM_TARGET = ROOT + '\\GAMMA\\mods\\Weapon Pack v2.1';
const amConfirm = replace => page('addModConfirm', 'ДОБАВИТЬ МОД — ПРОВЕРЬ', { sub: 'Проверь, что поставлю',
  lines: [L('Мод: Weapon Pack v2.1'), L('Папка: ' + AM_TARGET, 'muted'), L('Мод встанет первым в списке — с самым высоким приоритетом', 'accent')],
  data: { profile: M.play, name: 'Weapon Pack v2.1', target: AM_TARGET, files: 214, size: '38,1 МБ', wrap: false, replace: !!replace, backup: replace ? ROOT + '\\GAMMA Coop\\backup\\mods\\' : '', archive: 'Weapon Pack v2.1.zip', isDir: false },
  keys: [K('Esc', 'Отмена'), K('N', 'Другое имя'), K('Enter', 'Установить', { primary: true })] });
const amExists = () => page('addModExists', 'МОД С ТАКИМ ИМЕНЕМ УЖЕ ЕСТЬ', { sub: 'Такой мод уже стоит',
  lines: [L('Мод «Weapon Pack v2.1» уже стоит: ' + AM_TARGET, 'warn')],
  data: { profile: M.play, name: 'Weapon Pack v2.1', target: AM_TARGET, backup: ROOT + '\\GAMMA Coop\\backup\\mods\\' },
  keys: [K('Esc', 'Отмена'), K('N', 'Другое имя'), K('R', 'Заменить', { primary: true })] });
const amFomod = () => page('addModFomod', 'У МОДА СВОЙ УСТАНОВЩИК', { sub: 'Мод ставится через Mod Organizer',
  lines: [L('У мода свой установщик с выбором опций (FOMOD). Его ставит Mod Organizer: открой его → «Установить мод» (значок диска) → выбери этот архив.', 'warn')],
  data: { profile: M.play, input: 'C:\\Users\\Player\\Downloads\\Outfits Retexture 1.4.7z', name: 'Outfits Retexture 1.4.7z', isDir: false },
  keys: [K('Esc', 'Назад'), K('F', 'Показать архив'), K('Enter', 'Открыть Mod Organizer', { primary: true })] });
const amDone = host => page('addModDone', 'МОД ДОБАВЛЕН', { sub: 'Мод лежит первым в списке профиля',
  lines: [L('✓ Мод «Weapon Pack v2.1» добавлен в профиль «' + M.play + '»', 'ok'), L(host ? 'Пересохрани сборку — друзья получат мод по сети при запуске' : 'Если у хоста этого мода нет — у вас будет конфликт при игре вместе. Лучше пусть хост добавит мод у себя и пересохранит сборку.', host ? 'accent' : 'warn')],
  data: { profile: M.play, name: 'Weapon Pack v2.1', target: AM_TARGET, files: 214, size: '38,1 МБ', host: !!host, modlistBackup: ROOT + '\\GAMMA Coop\\backup\\addmod-20261209-211500\\' + M.play + '\\modlist.txt' },
  keys: host ? [K('A', 'Добавить ещё'), K('3', 'Сохранить сборку'), K('Enter', 'Готово', { primary: true })] : [K('A', 'Добавить ещё'), K('Enter', 'Готово', { primary: true })] });
/* settings, nickname, move (features B) */
const RENDERERS = ['Anomaly (DX11-AVX)', 'Anomaly (DX11)', 'Anomaly (DX10-AVX)', 'Anomaly (DX9)'];
/* team, achievements, update (features D+E) */
const cf = (sev, mod, kind, files, example, fix) => ({ sev, mod, kind, files, example, fix, fixText: { update: 'исправит сборка хоста', disable: 'выключи мод', rebuild: 'пересохрани сборку' }[fix] || '' });
const CONF = [cf(1, 'Gunslinger Guns', 'файлы отличаются', 12, 'gamedata/scripts/gunslinger_main.script', 'update'), cf(1, 'Dynamic Weather Plus', 'лишний мод', 5, 'gamedata/configs/weathers/w_clear.ltx', 'disable'),
  cf(2, 'Weapon Animations Pack', 'файлы отличаются', 40, 'gamedata/anims/weapons/ak74.anm', 'update'), cf(3, 'Russian Voice Pack', 'нет мода', 80, 'gamedata/sounds/npc/rus/voice1.ogg', 'update'), cf(4, 'HD Textures Mix', 'мод выключен', 300, 'gamedata/textures/wpn/wpn_ak74.dds', 'update')];
const TM = (id, nick, o) => Object.assign({ id, nick, pending: false, isHost: false, online: true, status: 'idle', statusText: 'в меню', app: 'Alpha 3', build: '3fa91c07', counts: [0, 0, 0, 0], key: id }, o || {});
const teamLite = (d, role, team, me) => ({ role, nick: 'Stalker', app: 'Alpha 3', team, inviteCodes: [], members: [], me: Object.assign({ state: 'none', host: '' }, me || {}), update: { state: 'none', text: '', frac: 0, zip: '' }, offline: false, why: '' });
const TEAM_BASE = { mode: 'host', why: '', role: 'host', nick: 'Stalker', nickSource: 'xrrazom', app: 'Alpha 3', team: 'Инвиктус', codes: ['26.10.20.30', '192.168.1.5'], members: [], sel: 0, conflicts: [], conflictTotal: 0, owner: '', ownerHost: false,
  me: { state: 'none', host: '', hostNick: '', team: '', checking: false, checked: '', error: '', reported: false }, update: { state: 'none', text: '', frac: 0 }, primary: '', canRebuild: false };
function teamSnap(data, keys, sel, lite, line) {
  const d = Object.assign({}, TEAM_BASE, data);
  return pageSnap(page('team', 'КОМАНДА', { sub: 'Друзья, их моды и конфликты', sel: sel || 0, lines: [L(line || 'Команда')], items: d.members.length ? d.members.map(m => m.nick) : null, data: d, keys }), { team: lite || teamLite(d, d.role, d.team) });
}
const teamMembersHost = () => [TM('m2', 'Новичок', { pending: true, online: false, statusText: 'ждёт ответа', app: '', build: '' }), TM('host', 'Stalker', { isHost: true, counts: [1, 0, 0, 0], detail: { place: 'Бар', faction: 'Долг', hp: 76, tone: 'ok', invictus: true } }), TM('m1', 'Бродяга', { status: 'game', statusText: 'в игре', counts: [2, 1, 1, 1], detail: { place: 'Затон', faction: 'Свобода', hp: 24, tone: 'bad', invictus: false } }), TM('m3', 'Сид', { online: false, statusText: 'не в сети', counts: [0, 0, 0, 0], build: '9c1de2a4', detail: { place: 'l05_bar', faction: '', hp: 55, tone: 'warn', invictus: false } })];
const teamHost = (selIdx) => {
  const ms = teamMembersHost(), s = ms[selIdx];
  const conf = selIdx === 2 ? CONF : (selIdx === 1 ? [cf(1, 'GAMMA Coop - Silent Inspect Voice', 'файлы отличаются', 2, 'gamedata/scripts/gc_voice.script', 'rebuild')] : []);
  const ks = [K('Esc', 'Назад')]; if (s.pending) { ks.push(K('N', 'Отклонить'), K('Y', 'Принять', { primary: true })); } else if (s.isHost) ks.push(K('3', 'Пересохранить сборку', { primary: true })); else ks.push(K('Del', 'Исключить', { danger: true }));
  ks.push(K('R', 'Переименовать'), K('X', 'Распустить', { danger: true }), K('E', 'Изменить ник'));
  const lite = teamLite({}, 'host', 'Инвиктус'); lite.members = ms.map(m => ({ id: m.id, nick: m.nick, online: m.online, state: m.pending ? 'pending' : 'member', counts: m.counts }));
  return teamSnap({ members: ms, sel: selIdx, conflicts: conf, conflictTotal: conf.length, owner: s.nick, ownerHost: !!s.isHost, primary: s.pending ? 'Y' : (s.isHost ? '3' : '') }, ks, selIdx, lite);
};
const teamLiteHost = () => { const l = teamLite({}, 'host', 'Инвиктус'); l.members = [{ id: 'host', online: true, state: 'member' }, { id: 'm1', online: true, state: 'member' }, { id: 'm2', online: false, state: 'pending' }]; return l; };
const FR_BASE = { mode: 'friendNone', role: 'friend', team: '', nickSource: 'windows' };
const teamFriend = (mode, me, o) => teamSnap(Object.assign({}, FR_BASE, { mode, me: Object.assign({ state: 'none', host: '', hostNick: '', team: '', checking: false, checked: '', error: '', reported: false }, me) }, o || {}),
  mode === 'friendNone' ? [K('Esc', 'Назад'), K('Enter', 'Вступить в команду', { primary: true })] : (mode === 'friendMember' ? [K('Esc', 'Назад'), K('L', 'Выйти из команды'), K('C', 'Проверить снова'), K('U', 'Обновиться с хоста', { primary: true })] : [K('Esc', 'Назад'), K('L', 'Выйти')]), 0,
  teamLite({}, 'friend', '', Object.assign({ state: 'none' }, me)));
const rosterFr = () => [TM('r0', 'Игорь', { isHost: true, detail: { place: 'Янтарь', faction: 'Учёные', hp: 100, tone: 'ok', invictus: true } }), TM('r1', 'Stalker', { counts: [1, 1, 0, 1], detail: { place: 'Тёмная долина', faction: '', hp: -1, tone: 'ok', invictus: false } }), TM('r2', 'Сид', { online: false, statusText: 'не в сети' })];
const teamFriendMember = (checking, upd) => teamFriend('friendMember', { state: 'member', host: '26.10.20.30', hostNick: 'Игорь', team: 'Инвиктус', checking, reported: !checking }, { team: 'Инвиктус', members: rosterFr(), conflicts: checking ? [] : CONF.slice(0, 3), conflictTotal: checking ? 0 : 3, update: upd || { state: 'none', text: '', frac: 0 } });
function achData(reset) {
  const G = ['Лаунчер', 'Деньги', 'Зона', 'Долг'], groups = [], items = [];
  const IC = ['loner', 'veteran', 'tourist', 'hunter', 'kidala', 'patron', 'nanny', 'charter', 'prepay', 'collector', 'brothers', 'obshchak'];
  G.forEach((g, gi) => { let done = 0; for (let k = 0; k < 6; k++) { const un = !reset && (k + gi) % 3 === 0, secret = k === 5, goal = [1, 10, 100, 5][(k + gi) % 4]; if (un && !secret) done++;
    const icon = k <= 2 ? 'ach/' + IC[(gi * 3 + k) % IC.length] + '.png' : (k === 4 ? 'ach/no_such_file.png' : '');   // k=3 no icon, k=4 a file that is missing (fallback), k=5 secret
    items.push({ id: gi + '_' + k, group: 'g' + gi, title: 'Достижение ' + (gi * 6 + k + 1) + (gi === 1 && k === 2 ? ' с очень длинным названием, которое переносится на несколько строк' : ''), desc: secret && !un ? '' : 'Описание цели номер ' + (k + 1), secret, unlocked: un, icon: secret && !un ? '' : icon, when: un ? '0' + (k + 1) + '.12.2026' : '', value: reset ? 0 : (un ? goal : Math.floor(goal / 3)), goal }); }
    groups.push({ id: 'g' + gi, title: g, done, total: 5 }); });
  const sv = items.filter(i => i.secret);
  return { mode: 'ok', why: '', groups, items, done: items.filter(i => i.unlocked).length, total: items.length, secret: { done: sv.filter(i => i.unlocked).length, total: sv.length } };
}
const achSnap = (d) => pageSnap(page('achievements', 'ДОСТИЖЕНИЯ', { sub: 'Прогресс, как в Steam', lines: [L('Открыто ' + d.done + ' из ' + d.total)], items: d.items ? d.items.map(i => i.title) : null, data: d, keys: d.mode === 'ok' ? [K('Esc', 'Назад'), K('Del', 'Сбросить прогресс', { danger: true })] : [K('Esc', 'Назад')] }));
const confirmSnap = (title, text, yes, nav) => pageSnap(page('confirm', title, { sub: 'Подтверди', lines: [L(text)], data: { nav, yes, text }, keys: [K('Esc', 'Отмена'), K('Enter', yes, { primary: true })] }));
const NEW_ROOT = 'E:\\GAMES\\STALKER_GAMMA';
const FR = { mode: 'friend', current: 'Alpha 3', latest: '', newer: false, error: '', mine: '3f04cc32', host: '4311f2b2', hostState: 'online', hostApp: 'Alpha 6', same: false };
const updLine = u => {
  if (!u || u.mode !== 'friend') return 'Установщик: Alpha 3 → вышла Alpha 4 — [U] обновить';
  const head = 'Установщик: ' + u.current + ' · сборка у тебя ' + (u.mine || 'нет');
  return u.hostState === 'online' ? (u.same ? head + ', у хоста такая же ✓' : head + ', у хоста ' + u.host + ' — [U] обновиться от хоста')
    : u.hostState === 'offline' ? head + ', хост не в сети — [U] проверить снова' : u.hostState === 'noaddr' ? head + ', адрес хоста неизвестен — [U] подробнее' : head + ', проверяю хост…';
};
const settingsPage = () => page('settings', 'НАСТРОЙКИ', { sub: 'Папки игры, ник для команды, переезд', sel: 0,
  lines: [L('Общие настройки: папки игры, ник для команды и переезд на другую папку или диск.', 'muted'), L('', 'text')],
  items: ['Папка игры: ' + ROOT, 'G.A.M.M.A. (Mod Organizer): ' + ROOT + '\\GAMMA', 'Anomaly: ' + ROOT + '\\ANOMALY', 'Ник для команды: ' + M.nick, 'Переехать с G.A.M.M.A. в другую папку…', updLine(M.upd), 'Запуск игры: Сразу в игру', 'Рендер при запуске: Авто (DX11-AVX, иначе DX11)', 'Роль этого ПК: ' + (M.noGame ? 'Сначала установи игру' : M.role === 'host' ? 'Хост' : M.role === 'friend' ? 'Друг' : 'не задана — определяется сама')],
  data: { role: M.role || '', roleOk: !M.noGame, root: ROOT, gamma: ROOT + '\\GAMMA', anomaly: ROOT + '\\ANOMALY', nick: M.nick, installer: M.upd || { mode: 'solo', current: 'Alpha 3', latest: 'Alpha 4', newer: true, error: '' }, startMode: M.startMode || 'game', uiScale: M.uiScale || 100, uiScalePending: !!M.uiScalePending, renderer: M.renderer || '', rendererLabel: M.renderer || 'Авто (DX11-AVX, иначе DX11)', renderers: RENDERERS },
  keys: [K('Esc', 'Назад'), K('Enter', 'Выбрать', { primary: true }), K('E', 'Ник'), K('M', 'Переехать')].concat(M.upd && M.upd.mode === 'friend' ? [K('U', 'Обновиться от хоста'), K('G', 'Обновить установщик с GitHub')] : [K('U', 'Проверить обновления')]).concat([K('S', 'Режим запуска'), K('R', 'Рендер'), K('H', 'Хост'), K('F', 'Друг')]) });
const hostUpdatePage = () => page('hostUpdate', 'ОБНОВИТЬСЯ ОТ ХОСТА', { sub: 'Скачаю только отличающиеся файлы',
  lines: [L('У хоста новая сборка: id 4311f2b2 от 09.12.2026 21:40, с HOST-PC, установщик хоста Alpha 6. У тебя: 3f04cc32, установщик Alpha 3.'), L('', 'text'), L('Скачаю только отличающиеся файлы и сразу применю; моды, которых нет у хоста, уйдут в резерв как обычно.', 'muted')],
  data: { host: '4311f2b2', mine: '3f04cc32', created: '09.12.2026 21:40', source: 'HOST-PC', hostApp: 'Alpha 6', app: 'Alpha 3' }, keys: [K('Esc', 'Назад'), K('Enter', 'Обновиться', { primary: true })] });
const hostOfflinePage = noaddr => page('hostOffline', noaddr ? 'АДРЕС ХОСТА НЕИЗВЕСТЕН' : 'ХОСТ НЕ В СЕТИ', { sub: 'Хост не ответил',
  lines: [L(noaddr ? 'Не знаю адрес хоста: вступи в его команду ([T] Команда → код приглашения) или загрузи его сборку ([2]).' : 'Хост не в сети — попроси его открыть GAMMA Coop или запустить игру. Нужен Radmin VPN у обоих.', 'warn')],
  data: { noaddr: !!noaddr, primary: 'R' }, keys: [K('Esc', 'Назад'), K('G', 'Обновить установщик с GitHub'), K('R', 'Проверить снова', { primary: true })] });
const mvLine = (tone, text) => ({ tone, text });
const moveCheckPage = (bad, sameDrive) => {
  const lines = bad
    ? [mvLine('bad', 'Закрой программы, запущенные из папки игры: ModOrganizer.exe, AnomalyDX11AVX.exe, GAMMA Coop.exe (игра, Mod Organizer, GAMMA Coop, всё из этой папки)'),
      mvLine('bad', 'Только латиница, цифры, _ и - (без пробелов, точек и русских букв)'),
      mvLine('bad', 'На диске E: свободно 41,2 ГБ, а нужно 106,3 ГБ (игра 104,3 ГБ + 2 ГБ запаса)'),
      mvLine('warn', 'Другой диск — копирование ~104,3 ГБ, примерно 12 мин; старая папка удалится только после проверки копии'),
      mvLine('warn', 'Папку синхронизирует Syncthing — после переезда поменяй путь в Syncthing'),
      mvLine('ok', 'В папке 104,3 ГБ, файлов: 412 877'), mvLine('ok', 'Ярлыки, которые обновлю: G.A.M.M.A..lnk, G.A.M.M.A. Coop.lnk')]
    : (sameDrive
      ? [mvLine('ok', 'В папке 104,3 ГБ, файлов: 412 877'), mvLine('ok', 'Тот же диск — переезд мгновенный (переименование папки)'), mvLine('ok', 'Ярлыки, которые обновлю: G.A.M.M.A..lnk, G.A.M.M.A. Coop.lnk'),
        mvLine('ok', 'Пути в ModOrganizer.ini и файлах GAMMA Coop поправлю сам; исключения Defender предложу обновить в конце')]
      : [mvLine('warn', 'Другой диск — копирование ~104,3 ГБ, примерно 12 мин; старая папка удалится только после проверки копии'), mvLine('ok', 'В папке 104,3 ГБ, файлов: 412 877'),
        mvLine('ok', 'Ярлыки, которые обновлю: G.A.M.M.A..lnk, G.A.M.M.A. Coop.lnk'), mvLine('ok', 'Пути в ModOrganizer.ini и файлах GAMMA Coop поправлю сам; исключения Defender предложу обновить в конце')]);
  const to = bad ? 'E:\\Мои игры\\Stalker GAMMA' : NEW_ROOT;
  return page('moveCheck', 'ПЕРЕЕЗД ИГРЫ', { sub: 'Проверь, что я сделаю, — ничего ещё не тронуто',
    lines: [L(ROOT + '  →  ' + to, 'muted')].concat(lines.map(l => L((l.tone === 'bad' ? '✗ ' : (l.tone === 'warn' ? '! ' : '✓ ')) + l.text, l.tone))),
    data: { from: ROOT, to, sameDrive: !!sameDrive, sizeBytes: 111980000000, files: 412877, lines, canGo: !bad, mode: sameDrive ? 'rename' : 'copy' },
    keys: bad ? [K('Esc', 'Отмена')] : [K('Esc', 'Отмена'), K('Enter', 'Переехать', { primary: true })] });
};
const moveDonePage = () => page('moveDone', 'ПЕРЕЕЗД ГОТОВ', { sub: 'Игра на новом месте',
  lines: [L('Игра переехала: ' + ROOT + '  →  ' + NEW_ROOT, 'ok')],
  data: { from: ROOT, to: NEW_ROOT, mode: 'copy', fixed: ['ModOrganizer.ini', 'FastCopy2.ini', 'fcpyPortableSettings.ini', 'installed.json', 'progress.json', 'launcher.json'], links: ['G.A.M.M.A..lnk', 'G.A.M.M.A. Coop.lnk'],
    warnings: ['Папку синхронизирует Syncthing — поменяй путь в Syncthing на новый.', 'Старую папку удалить не вышло, удали её сам: ' + ROOT + ' (игра уже работает из новой папки)'], oldDeleted: false, canOpen: true },
  keys: [K('Esc', 'В меню'), K('D', 'Обновить исключения Defender'), K('Enter', 'Открыть установщик из новой папки', { primary: true })] });
const movePendingPage = (state, confirm) => {
  const copy = state === 'copying';
  return page('movePending', confirm ? 'ОТМЕНИТЬ ПЕРЕЕЗД' : 'ПЕРЕЕЗД НЕ ЗАКОНЧЕН', { sub: 'Прошлый переезд не закончился',
    lines: confirm ? [L('Удалить недокопированную папку ' + NEW_ROOT + '? Старая папка с игрой не тронется.', 'warn')]
      : [L('Прошлый переезд игры не закончился (' + state + '): ' + ROOT + '  →  ' + NEW_ROOT, 'warn'), L('', 'text'),
        L(copy ? 'Копирование игры в новую папку не закончилось. Старая папка на месте и цела; копирование продолжится с того места, где остановилось.' : 'Копия игры в новой папке проверена, осталось удалить старую папку и поправить пути. Игре это не мешает.')],
    data: { from: ROOT, to: NEW_ROOT, state, mode: 'copy', note: '', choice: confirm ? 'confirm' : (copy ? 'copy' : 'finish'), confirm: !!confirm, why: '' },
    keys: confirm ? [K('Esc', 'Нет'), K('Enter', 'Да, удалить', { primary: true })] : (copy ? [K('Esc', 'Позже'), K('Del', 'Отменить'), K('Enter', 'Продолжить копирование', { primary: true })] : [K('Esc', 'Позже'), K('Enter', 'Закончить', { primary: true })]) });
};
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
const repairBuildConfirmLightPage = () => page('repairBuildConfirm', 'СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ', { sub: 'Проверь список модов',
  lines: [L('Соберу только нужные файлы: 5886 файлов из 64 модов, ≈4.1 ГБ до сжатия (целыми модами было бы ≈38.0 ГБ).'), L('У друга уберу 1 лишний файл настроек.', 'accent'),
    L('У тебя нет 2 файлов из отчёта — их пропущу (возможно, у тебя другая версия сборки).', 'warn'), L('', 'text'),
    L('У друга заменятся только эти файлы, остальное в его модах не трогаю. Нужен установщик Alpha 5 у друга (он обновится от тебя сам).', 'muted')],
  keys: [K('Esc', 'Назад'), K('Enter', 'Собрать', { primary: true })] });
const repairDoneLightPage = () => page('repairDone', 'ФАЙЛ ПОЧИНКИ ГОТОВ', { sub: 'Можно отправлять другу',
  lines: [L('✓ Файл починки сохранён', 'ok'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_repair_20261126-1510.zip', 'accent'), L('Файлов в нём: 5886 (модов 64), убрать у друга: 1', 'muted'), L('', 'text'),
    L('Отправь его другу (например через LocalSend). У него: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [4] Починить кооп (или [2]) — установщик сам найдёт файл и заменит только эти файлы. Нужен установщик Alpha 5 (он обновится от тебя сам).', 'warn')],
  keys: [K('O', 'Показать файл в папке'), K('Enter', 'В меню', { primary: true })] });
const repairDonePage = () => page('repairDone', 'ФАЙЛ ПОЧИНКИ ГОТОВ', { sub: 'Можно отправлять другу',
  lines: [L('✓ Файл починки сохранён', 'ok'), L('C:\\Users\\Player\\Downloads\\GAMMA_Coop_repair_20261126-1510.zip', 'accent'), L('Модов в нём: 2', 'muted'), L('', 'text'),
    L('Отправь его другу (например через LocalSend). У него: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [4] Починить кооп (или [2]) — установщик сам найдёт файл и заменит эти моды.', 'warn')],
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
  const doneLines = [L('На рабочем столе: ярлык «G.A.M.M.A. Coop» (с зажатым Shift — открывает это окно) и инструкция.'), L('', 'text')];
  if (mode === 'install') doneLines.push(L('скачано 18.4 ГБ за 74 мин · архив Anomaly удалён, свободно +9.6 ГБ', 'muted'));
  doneLines.push(L('Проверка целостности: всё целое — модов 578, файлов 71696, за 1.7 с', 'ok'));
  const wl = Math.max(0, Math.round((pm.wait || 0)));
  return base({ screen: 'progress', locked: true, progress: {
    title, phase: pm.phase, head, stages, items, more: cur === 4 ? 6 : 0, overall: f, count: modsDone + ' / ' + total,
    stats: [{ l: 'скачано', v: gb + ' ГБ' }].concat(pm.phase === 'running' ? [{ l: 'скорость', v: '12.3 МБ/с' }, f < 0.03 ? { l: 'осталось', v: 'считаю…' } : { l: 'осталось', v: eta.replace('~осталось ', '~') }] : []), net: 'сеть: напрямую · сон ПК запрещён', log: 'лог: gamma_coop_20261208-1405.log',
    overlay: ok, confirmText: mode === 'install' ? 'Остановить? Потом можно продолжить с места.' : 'Остановить? Изменённые моды будут возвращены как были.',
    wait: { left: String(Math.floor(wl / 60)).padStart(2, '0') + ':' + String(wl % 60).padStart(2, '0'), frac: 1 - wl / (65 * 60) },
    error: M.progErr || 'GitHub: не удалось скачать Stalker_GAMMA (HTTP 503)\nПроверь интернет или включи VPN и нажми «Повторить с места».\nПрогресс сохранён — установка продолжится с этого места.',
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
  home: () => homeSnap({ team: teamLiteHost() }),
  homeBanner: () => homeSnap({ banner: { text: 'Обновление не закончено — [R] вернуть моды как были', tone: 'bad', key: 'R', label: 'Вернуть как было' } }),
  homeResume: () => homeSnap({ banner: { text: 'Незаконченная установка: остановилась на «Моды», 08.12 14:05. [Enter] Продолжить', tone: 'warn', key: null, label: 'Продолжить', menu: 0 } }),
  homeOk: () => homeSnap({}, { build: BUILD_STATUS.build, sync: { tone: 'ok', text: 'Игра совпадает со сборкой хоста ✓' } }),
  homeNoGame: () => homeSnap({ hub: { sel: 0, status: { build: null, sync: null, noGame: true } }, app: Object.assign(base().app, { root: null, play: { profile: '', can: false, why: 'нет ярлыка GAMMA Coop.exe — сначала установи игру' }, radmin: { state: 'none', ip: '', gui: false } }) }),
  homeRadminOff: () => homeSnap({ app: Object.assign(base().app, { radmin: { state: 'off', ip: '', gui: false } }) }),
  homeRadminNone: () => homeSnap({ app: Object.assign(base().app, { radmin: { state: 'none', ip: '', gui: false } }) }),
  homeRadminNoGui: () => homeSnap({ app: Object.assign(base().app, { radmin: { state: 'on', ip: '26.10.20.30', gui: false } }) }),
  settings: () => pageSnap(settingsPage()),
  settingsScale: () => { M.uiScale = 130; M.uiScalePending = true; const s = pageSnap(settingsPage()); M.uiScale = null; M.uiScalePending = false; return s; },
  settingsFriend: () => { M.upd = FR; const s = pageSnap(settingsPage()); M.upd = null; return s; },
  settingsFriendSame: () => { M.upd = Object.assign({}, FR, { host: '3f04cc32', same: true }); const s = pageSnap(settingsPage()); M.upd = null; return s; },
  settingsFriendOffline: () => { M.upd = Object.assign({}, FR, { host: '', hostState: 'offline', hostApp: '' }); const s = pageSnap(settingsPage()); M.upd = null; return s; },
  settingsFriendChecking: () => { M.upd = Object.assign({}, FR, { host: '', hostState: 'checking', hostApp: '' }); const s = pageSnap(settingsPage()); M.upd = null; return s; },
  homeHostNewer: () => homeSnap({ banner: { text: 'Хост обновил сборку — [U] обновиться', tone: 'accent', key: 'U', label: 'Обновиться' }, team: teamLiteHost() }),
  hostUpdate: () => pageSnap(hostUpdatePage()),
  hostSame: () => pageSnap(page('info', 'СБОРКА ХОСТА', { sub: 'Готово', lines: [L('У тебя сборка хоста (id 3f04cc32), установщик Alpha 3', 'ok'), L('у хоста установщик Alpha 7 — подтянется со следующей сборкой хоста', 'muted')], data: { same: true, host: '3f04cc32' }, keys: [K('Enter', 'В меню', { primary: true })] })),
  hostOffline: () => pageSnap(hostOfflinePage(false)),
  hostNoaddr: () => pageSnap(hostOfflinePage(true)),
  settingsRoleHost: () => { M.role = 'host'; const s = pageSnap(settingsPage()); M.role = null; return s; },
  settingsRoleFriend: () => { M.role = 'friend'; const s = pageSnap(settingsPage()); M.role = null; return s; },
  settingsNoGame: () => { M.noGame = true; const s = pageSnap(settingsPage()); M.noGame = false; return s; },
  settingsMo2: () => { M.startMode = 'mo2'; M.renderer = 'Anomaly (DX11)'; const s = pageSnap(settingsPage()); M.startMode = null; M.renderer = null; return s; },
  rendererPick: () => pageSnap(page('rendererPick', 'РЕНДЕР ПРИ ЗАПУСКЕ', { sub: 'Каким запуском открывать игру', sel: 2, lines: [L('Каким запуском Anomaly открывать игру. «Авто» — DX11-AVX, а если его нет, то DX11.', 'muted')], items: ['Авто (DX11-AVX, иначе DX11)'].concat(RENDERERS), data: { current: 'Anomaly (DX11)', auto: 'Авто', renderers: RENDERERS }, keys: [K('Esc', 'Назад'), K('Enter', 'Выбрать', { primary: true })] })),
  teamHostNoTeam: () => teamSnap({ mode: 'hostNoTeam', team: '' }, [K('Esc', 'Назад'), K('Enter', 'Создать команду', { primary: true }), K('E', 'Изменить ник')], 0, teamLite({}, 'host', '')),
  teamHostPending: () => teamHost(0), teamHostSelf: () => teamHost(1), teamHostMember: () => teamHost(2),
  teamFriendNone: () => teamFriend('friendNone', { state: 'none' }), teamFriendRejected: () => teamFriend('friendNone', { state: 'rejected' }), teamFriendNoTeamHost: () => teamFriend('friendNone', { state: 'noteam' }),
  teamFriendPending: () => teamFriend('friendWait', { state: 'pending', host: '26.10.20.30' }), teamFriendLost: () => teamFriend('friendLost', { state: 'unreachable', host: '26.10.20.30' }),
  teamFriendChecking: () => teamFriendMember(true), teamFriendMember: () => teamFriendMember(false), teamFriendUpdating: () => teamFriendMember(false, { state: 'running', text: 'Скачиваю с хоста: 412 / 1180 МБ', frac: 0.35 }),
  teamOffline: () => teamSnap({ mode: 'offline', why: 'Лаунчер не отвечает — нет соединения с лаунчером', role: '', members: [] }, [K('Esc', 'Назад')], 0, { offline: true, why: 'Лаунчер не отвечает — нет соединения с лаунчером' }),
  teamConfirm: () => confirmSnap('РАСПУСТИТЬ КОМАНДУ', 'Распустить команду «Инвиктус»? Список участников пропадёт, друзьям придётся вступать заново.', 'Распустить', 'team'),
  achievements: () => achSnap(achData(false)), achievementsOffline: () => achSnap({ mode: 'offline', why: 'Лаунчер не отвечает — нет соединения с лаунчером' }),
  achConfirm: () => confirmSnap('СБРОСИТЬ ПРОГРЕСС', 'Удалить весь прогресс достижений? Открытые достижения и статистика обнулятся. Копия сохранится в GAMMA Coop\\achievements_backup.', 'Удалить', 'achievements'),
  homeUpdate: () => homeSnap({ banner: { text: 'Вышла Alpha 4 — обновить?', tone: 'accent', key: 'U', label: 'Обновить' }, app: Object.assign(base().app, { update: { latest: 'Alpha 4', current: 'Alpha 3' } }), team: teamLiteHost() }),
  homeTeamOffline: () => homeSnap({ team: { offline: true, why: 'Лаунчер не отвечает' } }),
  selfUpdate: () => pageSnap(page('selfUpdate', 'ОБНОВИТЬ УСТАНОВЩИК', { sub: 'Новая версия установщика и лаунчера', lines: [L('Обновить установщик и лаунчер до Alpha 4? Окно закроется и откроется снова.'), L('', 'text'), L('Сейчас у тебя Alpha 3. Файлы приложения скачаются с GitHub и заменятся; игра и моды не трогаются.', 'muted')], data: { current: 'Alpha 3', latest: 'Alpha 4' }, keys: [K('Esc', 'Не сейчас'), K('Enter', 'Обновить', { primary: true })] })),
  selfUpdateJob: () => jobSnap('Обновляю установщик до Alpha 4…', 'Скачиваю обновление', 0.42),
  moveCheckBad: () => pageSnap(moveCheckPage(true, false)), moveCheckSame: () => pageSnap(moveCheckPage(false, true)), moveCheckCopy: () => pageSnap(moveCheckPage(false, false)),
  moveProgress: () => jobSnap('Переезжаю — не закрывай окно', 'Копирую: 38,6 из 104,3 ГБ', 0.31), moveProgressRename: () => jobSnap('Переезжаю — не закрывай окно', 'Переименовываю папку…', 0.3),
  movePending: () => pageSnap(movePendingPage('copying')), movePendingFinish: () => pageSnap(movePendingPage('deleting-old')), movePendingConfirm: () => pageSnap(movePendingPage('copying', true)),
  moveDone: () => pageSnap(moveDonePage()),
  shots: () => pageSnap(shotsPage(false)), shotsEmpty: () => pageSnap(shotsPage(true)),
  logs: () => pageSnap(logsPage(0, false)), logsEmpty: () => pageSnap(logsPage(0, true)),
  chars: () => { M.chars = { sel: 0, open: null, friend: false }; return pageSnap(charsPage(M.chars)); },
  charsOpen: () => { M.chars = { sel: 0, open: 'katana_psych', friend: false }; return pageSnap(charsPage(M.chars)); },
  charsFriend: () => { M.chars = { sel: 1, open: null, friend: true }; return pageSnap(charsPage(M.chars)); },
  charsEmpty: () => pageSnap(charsPage({ state: 'empty' })), charsNoGame: () => pageSnap(charsPage({ state: 'nogame' })),
  charsConfirm: () => confirmSnap('УДАЛИТЬ ПЕРСОНАЖА', charsDelText, 'Удалить', 'chars'),
  playProfile: () => pageSnap(playProfilePage()),
  addModPick: () => pageSnap(amPick(false)), addModPickEmpty: () => pageSnap(amPick(true)), addModChoose: () => pageSnap(amChoose()), addModConfirm: () => pageSnap(amConfirm(false)), addModConfirmReplace: () => pageSnap(amConfirm(true)),
  addModExists: () => pageSnap(amExists()), addModFomod: () => pageSnap(amFomod()), addModDoneHost: () => pageSnap(amDone(true)), addModDoneFriend: () => pageSnap(amDone(false)),
  addModName: () => { M.editCtx = { validate: t => (t.trim() && !/[\\/:*?"<>|]/.test(t) ? null : { text: 'Имя пустое или с запрещёнными символами', tone: 'warn' }), done: () => go('addModConfirm') }; return pageSnap(amConfirm(false), { edit: editSpec('ИМЯ МОДА', 'Так мод будет называться в Mod Organizer. Без \\ / : * ? " < > |, до 80 символов.', 'Имя:', null, 'Weapon Pack v2.1') }); },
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
  integrityExtras: () => pageSnap(integrityExtrasPage(false)), integrityExtrasSelf: () => pageSnap(integrityExtrasPage(true)), extrasConfirm: () => pageSnap(extrasConfirmPage()), integrityAfterX: () => pageSnap(integrityAfterXPage()),
  repairOfferLight: () => pageSnap(repairOfferLightPage()), repairBuildConfirmLight: () => pageSnap(repairBuildConfirmLightPage()), repairDoneLight: () => pageSnap(repairDoneLightPage()),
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
  reinstallConfirm: () => pageSnap(reinstallConfirmPage()), stuckLoad: () => pageSnap(stuckLoadPage()),
  progModdbLimit: () => { M.progErr = 'ModDB временно ограничил загрузки (слишком много запросов). Ничего не сломалось, прогресс сохранён. Подожди примерно 59 мин и нажми «Повторить с места» — продолжит с места.'; return fixProgress('install', { f: 0.38, phase: 'failed', overlay: 'failed' })(); },
  error: () => pageSnap(errorPage()), info: () => pageSnap(infoPage()), gfxSaved: () => pageSnap(gfxSavedPage()), unknownKind: () => pageSnap(unknownPage()),
};
const GROUPS = [
  ['Главная', [['home', 'Главная (со сравнением)'], ['homeBanner', 'Баннер: обновление не закончено'], ['homeResume', 'Баннер: незаконченная установка'], ['homeOk', 'Игра совпадает'], ['homeEmpty', 'Ничего не загружено'], ['homeNoGame', 'Игры нет: первый запуск (установка первой, БЕТА)'], ['homeRadminOff', 'Radmin VPN не запущен'], ['homeRadminNone', 'Radmin VPN не установлен'], ['homeRadminNoGui', 'Radmin запущен, окна нет'], ['playProfile', 'Профиль для игры']]],
  ['Загрузка сборки', [['jobFind', 'ЖДИ: поиск сборки'], ['jobIndeterminate', 'ЖДИ: без процентов'], ['rootList', 'Несколько папок'], ['askRoot', 'Папка не найдена (диалог)'], ['buildList', 'Список сборок'], ['buildListEmpty', 'Сборок нет'], ['buildPathEdit', 'Свой путь к файлу'],
    ['diff', 'Что изменится (база другая)'], ['diffClean', 'Что изменится (чисто)'], ['diffNoList', 'Что изменится (без списка модов)'], ['same', 'Уже актуально'], ['sameGamma', 'Актуально, но база другая'], ['fullSync', 'Полная синхронизация'], ['closeGame', 'Закрой игру']]],
  ['Сохранение', [['profilePick', 'Выбор профиля'], ['jobSave', 'ЖДИ: сборка'], ['saved', 'Сборка готова'], ['savedRename', 'Переименовать профиль']]],
  ['Починка', [['repairConfirm', 'Починить кооп'], ['repairOffer', 'Файл починки от хоста'], ['repairOfferLight', 'Файл починки от хоста: только файлы'], ['pending', 'Обновление не закончено']]],
  ['Целостность', [['integrityOk', 'Всё целое'], ['integrityBad', 'Найдены проблемы'], ['integrityExtras', 'Лишние файлы настроек'], ['integrityExtrasSelf', 'Лишние файлы настроек: хост не нужен'], ['extrasConfirm', 'Убрать лишние файлы: подтверждение'], ['integrityAfterX', 'После [X]: всё целое']]],
  ['Добавить мод', [['addModPick', 'Выбор архива'], ['addModPickEmpty', 'Архивов в Загрузках нет'], ['addModChoose', 'Несколько вариантов'], ['addModName', 'Имя мода (диалог)'], ['addModConfirm', 'Проверь и установи'], ['addModConfirmReplace', 'Установка с заменой'],
    ['addModExists', 'Такой мод уже есть'], ['addModFomod', 'FOMOD: ставить через MO2'], ['addModDoneHost', 'Готово (хост)'], ['addModDoneFriend', 'Готово (друг)']]],
  ['Установка', [['install', 'Шаг 1 (проверки идут)'], ['installDone', 'Шаг 1 (проверки готовы)'], ['installFail', 'Шаг 1 (проблемы)'], ['installResume', 'Шаг 1 (продолжить)'], ['installPath', 'Смена папки'], ['consent', 'Согласие']]],
  ['Прогресс и окна', [['progRun', 'Установка идёт'], ['progLoad', 'Загрузка сборки идёт'], ['progRepair', 'Починка идёт'], ['progPaused', 'Пауза'], ['progRate', 'ModDB просит ждать'], ['progFailed', 'Ошибка'], ['progDone', 'Готово (установка)'], ['progLoadDone', 'Готово (сборка)'],
    ['progConfirmStop', 'Остановить? (установка)'], ['progConfirmStopUpd', 'Остановить? (обновление)'], ['progRollback', 'Откат обновления'], ['progLog', 'Лог']]],
  ['Клавиши / Графика / Вылеты', [['keys', 'Клавиши'], ['keysNoHost', 'Клавиши без хоста'], ['keysOnlyConf', 'Только конфликты'], ['keysCapture', 'Ждём клавишу'], ['keysSave', 'Сохранить?'], ['keysTake', 'Взять клавиши хоста?'],
    ['gfx', 'Графика'], ['gfxPreset', 'Графика: пресет Средний'], ['gfxModal', 'Графика: несохранённое'], ['crashes', 'Вылеты'], ['crashesEmpty', 'Вылетов нет'], ['shots', 'Скриншоты'], ['shotsEmpty', 'Скриншотов нет'], ['logs', 'Логи'], ['logsEmpty', 'Логов нет']]],
  ['Мои персонажи', [['chars', 'Список'], ['charsOpen', 'Развёрнутый персонаж'], ['charsFriend', 'Подсказка для друга'], ['charsEmpty', 'Сейвов нет'], ['charsNoGame', 'Игры нет'], ['charsConfirm', 'Удалить персонажа?']]],
  ['Команда и достижения', [['teamHostNoTeam', 'Хост: команды нет'], ['teamHostPending', 'Хост: заявка ждёт'], ['teamHostSelf', 'Хост: его конфликты'], ['teamHostMember', 'Хост: конфликты друга'], ['teamFriendNone', 'Друг: не в команде'], ['teamFriendRejected', 'Друг: отклонили'], ['teamFriendNoTeamHost', 'Друг: у хоста нет команды'], ['teamFriendPending', 'Друг: ждём хоста'], ['teamFriendLost', 'Друг: хост недоступен'], ['teamFriendChecking', 'Друг: проверяю моды'], ['teamFriendMember', 'Друг: в команде, конфликты'], ['teamFriendUpdating', 'Друг: обновляюсь с хоста'], ['teamOffline', 'Лаунчер не отвечает'], ['teamConfirm', 'Подтверждение (роспуск)'], ['achievements', 'Достижения'], ['achievementsOffline', 'Достижения: офлайн'], ['achConfirm', 'Сброс прогресса']]],
  ['Обновление и запуск', [['homeUpdate', 'Главная: вышла новая версия'], ['homeTeamOffline', 'Главная: лаунчер не запущен'], ['selfUpdate', 'Обновить установщик?'], ['selfUpdateJob', 'Обновляю…'], ['homeHostNewer', 'Главная: хост обновил сборку'], ['hostUpdate', 'Обновиться от хоста'], ['hostSame', 'У тебя сборка хоста'], ['hostOffline', 'Хост не в сети'], ['hostNoaddr', 'Адрес хоста неизвестен'], ['settingsFriend', 'Настройки: друг, у хоста новее'], ['settingsFriendSame', 'Настройки: друг, сборка такая же'], ['settingsFriendOffline', 'Настройки: друг, хост не в сети'], ['settingsFriendChecking', 'Настройки: друг, проверяю хост'], ['settingsScale', 'Настройки: масштаб 130 %'], ['settingsMo2', 'Настройки: Mod Organizer + рендер'], ['rendererPick', 'Выбор рендера']]],
  ['Настройки и переезд', [['settings', 'Общие настройки (роль не задана)'], ['settingsRoleHost', 'Настройки: роль «Хост»'], ['settingsRoleFriend', 'Настройки: роль «Друг»'], ['settingsNoGame', 'Настройки: игры нет'], ['moveCheckBad', 'Проверка: есть красные пункты'], ['moveCheckSame', 'Проверка: тот же диск'], ['moveCheckCopy', 'Проверка: другой диск'], ['moveProgress', 'Переезд: копирование'], ['moveProgressRename', 'Переезд: переименование'],
    ['movePending', 'Не закончен: копирование'], ['movePendingFinish', 'Не закончен: осталось удалить старую'], ['movePendingConfirm', 'Не закончен: подтвердить отмену'], ['moveDone', 'Игра переехала']]],
  ['Для хоста', [['repairHelper', 'Отчёты друзей'], ['repairHelperEmpty', 'Отчётов нет'], ['repairModsEdit', 'Выбрать моды сам'], ['repairBuildConfirm', 'Собрать файл починки'], ['repairBuildConfirmLight', 'Собрать только нужные файлы'], ['repairDone', 'Файл починки готов'], ['repairDoneLight', 'Файл готов: только нужные файлы'], ['basePlan', 'База G.A.M.M.A.: план'], ['basePlanWarn', 'База G.A.M.M.A.: часть пропущена'], ['baseDone', 'Файл базы готов']]],
  ['Служебные', [['reinstallConfirm', 'Переустановка: игра уже стоит'], ['stuckLoad', 'Загрузка поверх незаконченной установки'], ['progModdbLimit', 'Ошибка: ModDB ограничил загрузки'], ['error', 'Ошибка'], ['info', 'Сообщение'], ['gfxSaved', 'Графика сохранена'], ['unknownKind', 'Неизвестный вид (общий шаблон)']]],
];

/* ---------- engine ---------- */
function clearTimers() { M.timers.forEach(t => { clearTimeout(t); clearInterval(t); }); M.timers = []; }
function push() {
  if (!M.cur) return;
  M.cur.app.sim = M.sim;
  window.GC.receive({ t: 'state', s: clone(M.cur) });
}
function go(name) {
  clearTimers(); M.editCtx = null; M.name = name; if (name !== 'progModdbLimit') M.progErr = null;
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
  else if (p && p.kind === 'logs' && p.items) M.cur = pageSnap(logsPage(i, false));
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
const nav = { C: () => go('chars'), T: () => go('teamHostPending'), A: () => go('achievements'), U: () => go('selfUpdate'), N: () => go('settings'), M: () => go('addModPick'), P: () => go('playProfile'), K: () => go('keys'), V: () => go('gfx'), L: () => go('crashes'), S: () => go('shots'), J: () => go('logs'),
  D: () => toast('Открываю ModDB в браузере (в макете — только сообщение)', 'ok'), W: () => toast('Radmin VPN: в макете — только сообщение', 'muted'),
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
    if (k === 'U' && M.cur.banner && M.cur.banner.key === 'U' && /^Хост/.test(M.cur.banner.text)) { runJob('Ищу хост…', 'спрашиваю у хоста, какая у него сборка', 900, () => go('hostUpdate'), 'home'); return true; }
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
  settings(k) {
    const p = M.cur.page;
    if (k === 'Down') { p.sel = Math.min(5, p.sel + 1); push(); return true; }
    if (k === 'Up') { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    const fr = !!(p.data && p.data.installer && p.data.installer.mode === 'friend'), back = fr ? 'settingsFriend' : 'settings';
    const friendFlow = () => { const u = p.data.installer; runJob('Ищу хост…', 'спрашиваю у хоста, какая у него сборка', 900, () => go(u.hostState === 'offline' ? 'hostOffline' : u.hostState === 'noaddr' ? 'hostNoaddr' : (u.hostState === 'online' && u.same ? 'hostSame' : 'hostUpdate')), back); };
    if (k === 'U' && fr) { friendFlow(); return true; }
    if (k === 'G' && fr) { runJob('Проверяю обновления…', 'смотрю GitHub', 900, () => go('selfUpdate'), back); return true; }
    const nickEdit = () => openEdit(editSpec('НИК ДЛЯ КОМАНДЫ', 'Так тебя увидят друзья в команде. До 32 символов.', 'Ник:', null, M.nick), { validate: t => (t.length > 32 ? { text: 'Ник длиннее 32 символов (сейчас ' + t.length + ')', tone: 'warn' } : (t ? null : { text: 'Ник не может быть пустым', tone: 'warn' })), done: t => { M.nick = t; go('settings'); toast('Ник сохранён: ' + t, 'ok'); } });
    const moveEdit = () => openEdit(editSpec('НОВАЯ ПАПКА ДЛЯ ИГРЫ', 'Новая папка: латиница, цифры, _ и -, например D:\\GAMES\\STALKER_GAMMA', 'Папка:', 'folder'), { browse: 'folder', validate: t => (t.trim() ? null : { text: 'Впиши путь новой папки', tone: 'warn' }), done: t => runJob('Проверяю, можно ли переехать…', 'Считаю файлы… 120000', 1200, () => go(/\s|[А-Яа-я]/.test(t) ? 'moveCheckBad' : 'moveCheckCopy'), 'settings') });
    if (k === 'E') { nickEdit(); return true; }
    if (k === 'H' || k === 'F') { M.role = k === 'H' ? 'host' : 'friend'; go('settings'); toast(k === 'H' ? 'Этот ПК — хост. Лаунчер переключится в течение 30 секунд' : 'Этот ПК — друг. Лаунчер переключится в течение 30 секунд', 'ok', 6); return true; }
    if (k === 'M') { moveEdit(); return true; }
    if (k === 'Enter') { if (p.sel < 3) toast('Открываю папку в проводнике (в макете — только сообщение)', 'muted'); else if (p.sel === 3) nickEdit(); else if (p.sel === 5) { if (fr) friendFlow(); else go('selfUpdate'); } else moveEdit(); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  hostUpdate(k) {
    if (k === 'Enter') { runJob('Скачиваю сборку с хоста…', 'скачано 412 / 1180 МБ', 2200, () => startProgress('load'), 'hostUpdate'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  hostOffline(k) {
    const na = !!M.cur.page.data.noaddr;
    if (k === 'R') { runJob('Ищу хост…', 'спрашиваю у хоста, какая у него сборка', 1000, () => go(na ? 'hostNoaddr' : 'hostOffline'), na ? 'hostNoaddr' : 'hostOffline'); return true; }
    if (k === 'G') { runJob('Проверяю обновления…', 'смотрю GitHub', 900, () => go('selfUpdate'), na ? 'hostNoaddr' : 'hostOffline'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  moveCheck(k) {
    const p = M.cur.page;
    if (k === 'Enter' && p.data.canGo) { runJob('Переезжаю — не закрывай окно', 'Копирую: 38,6 из 104,3 ГБ', 2600, () => go('moveDone'), 'settings'); return true; }
    if (k === 'Esc') { go('settings'); return true; }
    return false;
  },
  moveDone(k) {
    if (k === 'D') { toast('Исключения Defender обновлены: новые папки добавлены, старые убраны', 'ok', 6); return true; }
    if (k === 'Enter') { go('home'); toast('Открываю установщик из новой папки (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  movePending(k) {
    const p = M.cur.page;
    if (k === 'Del' && p.data.choice === 'copy') { M.cur = pageSnap(movePendingPage('copying', true)); push(); return true; }
    if (k === 'Enter') { if (p.data.confirm) { go('settings'); toast('Недокопированная папка удалена', 'ok'); } else runJob('Переезжаю — не закрывай окно', 'Продолжаю с места остановки', 1800, () => go('moveDone'), 'home'); return true; }
    if (k === 'Esc') { if (p.data.confirm) { M.cur = pageSnap(movePendingPage('copying')); push(); } else go('home'); return true; }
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
  integrity(k) {
    if (k === 'O') { toast('Открыл отчёт в папке (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'X' && M.cur.page.data && M.cur.page.data.extras > 0) { go('extrasConfirm'); return true; }
    if (k === 'Enter' || k === 'Esc') { go('home'); return true; }
    return false;
  },
  extrasConfirm(k) {
    if (k === 'Enter') { runJob('Переношу лишние файлы настроек…', 'перенос: 1 / 2', 1200, () => go('integrityAfterX'), 'extrasConfirm'); return true; }
    if (k === 'Esc') { go('integrityExtras'); return true; }
    return false;
  },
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
  shots(k) {
    const p = M.cur.page, n = p.items ? p.items.length : 0;
    if (k === 'Down' && n) { p.sel = Math.min(n - 1, p.sel + 1); push(); return true; }
    if (k === 'Up' && n) { p.sel = Math.max(0, p.sel - 1); push(); return true; }
    if (k === 'C' && n) { toast(p.data.files[p.sel].img ? 'Картинка скопирована — вставь её через Ctrl+V' : 'DDS нельзя скопировать картинкой — открой папку', p.data.files[p.sel].img ? 'ok' : 'warn'); return true; }
    if (k === 'F' && n) { toast('Показал файл в папке (в макете — только сообщение)', 'muted'); return true; }
    if ((k === 'O' || k === 'Enter') && (n || k === 'O')) { toast('Открываю (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  chars(k) {
    const m = M.chars || (M.chars = { sel: 0, open: null, friend: false }), n = CHARS.length, p = M.cur.page, list = p.data.state === 'list';
    const redo = () => { M.cur = pageSnap(charsPage(m)); push(); return true; };
    if (!list) { if (k === 'R') { toast('Читаю сейвы…', 'muted', 2); return true; } if (k === 'Esc') { go('home'); return true; } return false; }
    if (k === 'Down') { m.sel = Math.min(n - 1, m.sel + 1); return redo(); }
    if (k === 'Up') { m.sel = Math.max(0, m.sel - 1); return redo(); }
    if (k === 'Enter') { m.open = m.open === CHARS[m.sel].name ? null : CHARS[m.sel].name; return redo(); }
    if (k === 'O') { toast('Открываю папку с сейвом (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'B') { toast('Копия готова: ' + ROOT + '\\GAMMA Coop\\saves_backup\\' + CHARS[m.sel].name + '_20261209-213000.zip', 'ok'); return true; }
    if (k === 'R') { toast('Читаю сейвы…', 'muted', 2); return true; }
    if (k === 'Del') { M.cur = confirmSnap('УДАЛИТЬ ПЕРСОНАЖА', charsDelText.replace('katana_psych', CHARS[m.sel].name), 'Удалить', 'chars'); push(); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
  },
  logs(k) {
    const p = M.cur.page, n = p.items ? p.items.length : 0;
    if ((k === 'Down' || k === 'Up') && n) { const s = Math.max(0, Math.min(n - 1, p.sel + (k === 'Down' ? 1 : -1))); M.cur = pageSnap(logsPage(s, false)); push(); return true; }
    if (k === 'C') { toast('Скопировал весь лог', 'ok'); return true; }
    if (k === 'O' || k === 'Enter') { toast('Открываю (в макете — только сообщение)', 'muted'); return true; }
    if (k === 'Esc') { go('home'); return true; }
    return false;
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
  addMod(k) {
    const p = M.cur.page, n = p.items ? p.items.length : 0, kind = p.kind;
    if (k === 'P') { go('playProfile'); return true; }
    if ((k === 'Down' || k === 'Up') && n) { p.sel = Math.max(0, Math.min(n - 1, p.sel + (k === 'Down' ? 1 : -1))); push(); return true; }
    if (kind === 'addModPick') {
      if (k === 'Enter' && n) { runJob('Распаковываю архив', 'Weapon Pack v2.1.zip', 1100, () => go('addModName'), 'addModPick'); return true; }
      if (k === 'O') { toast('Откроется окно выбора файла (в макете — только сообщение)', 'muted'); return true; }
      if (k === 'D') { toast('Открываю ModDB в браузере (в макете — только сообщение)', 'ok'); return true; }
    } else if (kind === 'addModChoose') { if (k === 'Enter') { go('addModName'); return true; } }
    else if (kind === 'addModConfirm') {
      if (k === 'N') { go('addModName'); return true; }
      if (k === 'Enter') { runJob('Ставлю мод', 'копирую файлы: 214', 1500, () => go('addModDoneHost'), 'addModConfirm'); return true; }
    } else if (kind === 'addModExists') {
      if (k === 'R') { go('addModConfirmReplace'); return true; }
      if (k === 'N') { go('addModName'); return true; }
    } else if (kind === 'addModFomod') {
      if (k === 'Enter') { toast('Открываю Mod Organizer (в макете — только сообщение)', 'ok'); return true; }
      if (k === 'F') { toast('Показал архив в папке (в макете — только сообщение)', 'muted'); return true; }
    } else if (kind === 'addModDone') {
      if (k === 'A') { go('addModPick'); return true; }
      if (k === '3') { toast('Сохранение сборки (в макете — только сообщение)', 'muted'); return true; }
      if (k === 'Enter') { go('home'); return true; }
    }
    if (k === 'Esc') { go(kind === 'addModConfirm' || kind === 'addModExists' ? 'home' : (kind === 'addModPick' ? 'home' : 'addModPick')); return true; }
    return false;
  },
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
const KEY_BY_KIND = { settings: 'settings', moveCheck: 'moveCheck', moveDone: 'moveDone', movePending: 'movePending', playProfile: 'playProfile', buildList: 'buildList', diff: 'diff', same: 'same', fullSync: 'fullSync', closeGame: 'closeGame', profilePick: 'profilePick', saved: 'saved', repairConfirm: 'repairConfirm', repairOffer: 'repairOffer', pending: 'pending',
  integrity: 'integrity', extrasConfirm: 'extrasConfirm', keys: 'keys', gfx: 'gfx', crashes: 'crashes', shots: 'shots', chars: 'chars', logs: 'logs', repairHelper: 'repairHelper', repairBuildConfirm: 'repairBuildConfirm', repairDone: 'repairDone', basePlan: 'basePlan', baseDone: 'baseDone',
  team: 'generic', achievements: 'generic', confirm: 'generic', selfUpdate: 'generic', hostUpdate: 'hostUpdate', hostOffline: 'hostOffline', rendererPick: 'generic',
  addModPick: 'addMod', addModChoose: 'addMod', addModConfirm: 'addMod', addModExists: 'addMod', addModFomod: 'addMod', addModDone: 'addMod',
  rootList: 'generic', askRoot: 'generic', error: 'generic', info: 'generic', mystery: 'generic' };

function onAction(a) {
  if (a.a === 'ready') { go((location.hash || '').slice(1) in F ? location.hash.slice(1) : 'home'); return; }
  if (!M.cur) return;
  if (a.a === 'uiScale') { M.uiScale = Math.max(80, Math.min(150, Math.round((+a.v || 100) / 10) * 10)); if (M.cur.page && M.cur.page.kind === 'settings') { M.cur.page.data.uiScale = M.uiScale; M.cur.page.data.uiScalePending = false; push(); } return; }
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
