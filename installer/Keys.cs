using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace GammaCoop
{
    // one line of the key screen: a game action (user.ltx) or an MCM key (axr_options.ltx)
    public class KeyRow
    {
        public bool Header;                       // a group title, not a key
        public string Group = "", Id = "", Name = "";
        public bool Mcm;
        public string Own = "", OwnSec = "";      // key names without the "k" (LMENU, W, mouse1); "" = not bound
        public string OrigOwn = "", OrigSec = "";
        public string Host = "", HostSec = "";
        public bool HostKnown;                    // the host's build says something about this row
        public int ModCode, OrigMod;              // MCM: modifier next to the key: 0 none, 1 Shift, 2 Ctrl, 3 Alt
        public string ModPath = "";               // MCM: the entry that holds the modifier ("" = none found)
        public bool ModUnknown;                   // MCM: the modifier entry holds something that is not 0..3
        public int Mode;                          // MCM: 0 press, 1 double tap, 2 hold
        public int HostMod = -1;                  // the host's modifier value if its file has the entry, else -1
        public bool HasMod { get { return ModCode != 0; } }
        public char Flag = ' ';                   // '!' conflict, '?' maybe not a conflict (modifier)
        public string Note = "";                  // who else uses the same key
        public bool Changed { get { return Own != OrigOwn || OwnSec != OrigSec || ModCode != OrigMod; } }
    }

    public class KeyModel
    {
        public List<KeyRow> Rows = new List<KeyRow>();
        public bool HasHost;
        public string HostFrom = "";
        public string UserPath = "", McmPath = "";
        public int Conflicts, Possible;           // keys used twice for sure / maybe (modifier, mode, same mod)
    }

    // everything Build needs, as plain text (so that it can be tested without a game folder)
    public class KeyInput
    {
        public string UserLtx = "", McmText = "";
        public string Xml;                        // ui_keybinding.xml; null = the built-in list
        public string HostBinds, HostMcm;         // null = no host build
        public HashSet<string> KeyBindIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);      // ui_mcm_* strings, Russian
        public Dictionary<string, string> TextsEng = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // the same in English
    }

    public static class Keys
    {
        public const string McmGroup = "Моды (MCM)", OtherGroup = "Прочее";

        // ------------------------------------------------------------ key names
        static readonly Dictionary<int, string> Dik = new Dictionary<int, string>();
        static readonly Dictionary<string, int> DikRev = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> ActionNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> GroupNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static void D(int code, string name) { Dik[code] = name; DikRev[name] = code; }

        static Keys()
        {
            D(1, "ESCAPE");
            for (int i = 0; i < 9; i++) D(2 + i, (i + 1).ToString());
            D(11, "0");
            D(12, "MINUS"); D(13, "EQUALS"); D(14, "BACK"); D(15, "TAB");
            string q = "QWERTYUIOP", a = "ASDFGHJKL", z = "ZXCVBNM";
            for (int i = 0; i < q.Length; i++) D(16 + i, q[i].ToString());
            D(26, "LBRACKET"); D(27, "RBRACKET"); D(28, "RETURN"); D(29, "LCONTROL");
            for (int i = 0; i < a.Length; i++) D(30 + i, a[i].ToString());
            D(39, "SEMICOLON"); D(40, "APOSTROPHE"); D(41, "GRAVE"); D(42, "LSHIFT"); D(43, "BACKSLASH");
            for (int i = 0; i < z.Length; i++) D(44 + i, z[i].ToString());
            D(51, "COMMA"); D(52, "PERIOD"); D(53, "SLASH"); D(54, "RSHIFT"); D(55, "MULTIPLY"); D(56, "LMENU"); D(57, "SPACE"); D(58, "CAPITAL");
            for (int i = 0; i < 10; i++) D(59 + i, "F" + (i + 1));
            D(69, "NUMLOCK"); D(70, "SCROLL");
            D(71, "NUMPAD7"); D(72, "NUMPAD8"); D(73, "NUMPAD9"); D(74, "SUBTRACT");
            D(75, "NUMPAD4"); D(76, "NUMPAD5"); D(77, "NUMPAD6"); D(78, "ADD");
            D(79, "NUMPAD1"); D(80, "NUMPAD2"); D(81, "NUMPAD3"); D(82, "NUMPAD0"); D(83, "DECIMAL");
            D(87, "F11"); D(88, "F12"); D(112, "KANA"); D(121, "CONVERT"); D(123, "NOCONVERT"); D(125, "YEN"); D(144, "PREVTRACK"); D(148, "KANJI");
            D(156, "NUMPADENTER"); D(157, "RCONTROL"); D(181, "DIVIDE"); D(183, "SYSRQ"); D(184, "RMENU"); D(197, "PAUSE");
            D(199, "HOME"); D(200, "UP"); D(201, "PRIOR"); D(203, "LEFT"); D(205, "RIGHT"); D(207, "END"); D(208, "DOWN"); D(209, "NEXT");
            D(210, "INSERT"); D(211, "DELETE"); D(219, "LWIN"); D(220, "RWIN"); D(221, "APPS");
            for (int i = 0; i < 8; i++) D(337 + i, "mouse" + (i + 1));      // MCM: mouse buttons are codes 337..344

            string[] lb = {
                "LMENU=Левый Alt", "RMENU=Правый Alt", "LCONTROL=Левый Ctrl", "RCONTROL=Правый Ctrl", "LSHIFT=Левый Shift", "RSHIFT=Правый Shift",
                "SPACE=Пробел", "GRAVE=~ (Ё)", "RETURN=Enter", "NUMPADENTER=Num Enter", "ESCAPE=Esc", "PRIOR=PgUp", "NEXT=PgDn", "BACK=Backspace",
                "CAPITAL=CapsLock", "MULTIPLY=Num *", "ADD=Num +", "SUBTRACT=Num -", "DECIMAL=Num .", "DIVIDE=Num /", "NUMLOCK=NumLock", "SCROLL=ScrollLock",
                "MINUS=-", "EQUALS==", "LBRACKET=[", "RBRACKET=]", "SEMICOLON=;", "APOSTROPHE='", "BACKSLASH=\\", "COMMA=,", "PERIOD=.", "SLASH=/",
                "LWIN=Win", "RWIN=Win (правая)", "APPS=Меню", "UP=Вверх", "DOWN=Вниз", "LEFT=Влево", "RIGHT=Вправо", "SYSRQ=PrtScr",
                "mouse1=ЛКМ", "mouse2=ПКМ", "mouse3=Колесо (клик)", "mouse4=Мышь 4", "mouse5=Мышь 5", "mouse6=Мышь 6", "mouse7=Мышь 7", "mouse8=Мышь 8" };
            foreach (string s in lb) { int e = s.IndexOf('='); Labels[s.Substring(0, e)] = s.Substring(e + 1); }
            for (int i = 0; i <= 9; i++) Labels["NUMPAD" + i] = "Num " + i;

            foreach (string raw in ActionTable.Split(new char[] { ';', '\n' }))
            {
                string s = raw.Trim();
                int e = s.IndexOf('=');
                if (e > 0) ActionNames[s.Substring(0, e)] = s.Substring(e + 1);
            }
            foreach (string raw in GroupTable.Split(';'))
            {
                int e = raw.IndexOf('=');
                if (e > 0) GroupNames[raw.Substring(0, e)] = raw.Substring(e + 1);
            }
        }

        const string GroupTable = "kb_grp_direction=Обзор;kb_grp_movement=Движение;kb_grp_weapons=Оружие;kb_grp_inventory=Снаряжение;kb_grp_pda=КПК и музыка;kb_grp_companions=Компаньоны;kb_grp_common=Общее;kb_grp_mods=Моды";

        const string ActionTable =
            "left=Поворот влево; right=Поворот вправо; up=Взгляд вверх; down=Взгляд вниз\n" +
            "forward=Вперёд; back=Назад; lstrafe=Шаг влево; rstrafe=Шаг вправо; llookout=Наклон влево; rlookout=Наклон вправо\n" +
            "jump=Прыжок; crouch=Присесть; accel=Тихий шаг / низкий присед; sprint_toggle=Бег; freelook=Свободный обзор\n" +
            "wpn_1=Нож; wpn_2=Пистолет; wpn_3=Основное оружие; wpn_4=Граната; wpn_5=Бинокль; wpn_6=Болт\n" +
            "wpn_next=Выбор патронов; next_slot=Следующее оружие; prev_slot=Предыдущее оружие; wpn_fire=Стрельба; wpn_zoom=Прицеливание\n" +
            "custom22=Перезарядка / устранить заклинивание; wpn_reload=Перезарядка (старая клавиша); wpn_func=Подствольник\n" +
            "wpn_firemode_next=Режим огня: следующий; wpn_firemode_prev=Режим огня: предыдущий; wpn_zoom_inc=Прицел: приблизить; wpn_zoom_dec=Прицел: отдалить\n" +
            "custom13=Глушитель; custom19=Быстрый бросок гранаты; custom15=Разрядить всё оружие; safemode=Опустить / поднять оружие\n" +
            "inventory=Инвентарь; torch=Фонарик; show_detector=Детектор; night_vision=Ночное видение; custom14=Счётчик Гейгера\n" +
            "cam_zoom_in=Протереть маску; drop=Выбросить предмет; quick_use_1=Быстрый слот 1; quick_use_2=Быстрый слот 2; quick_use_3=Быстрый слот 3; quick_use_4=Быстрый слот 4; cam_zoom_out=Анимации предметов\n" +
            "active_jobs=КПК; custom20=Карта; scores=Задания; custom7=Радио вкл/выкл; custom8=Плеер вкл/выкл; custom9=Громкость +; custom10=Громкость −; custom11=Следующий трек; custom12=Предыдущий трек; custom16=Сменить канал / плейлист\n" +
            "custom18=Колесо компаньонов; custom1=Компаньоны: режим боя; custom2=Компаньоны: движение; custom3=Компаньоны: идти к точке; custom4=Компаньоны: укрытие; custom5=Компаньоны: сбор добычи; custom23=Телепорт компаньонов\n" +
            "use=Использовать / подобрать; cam_1=Вид от первого лица; cam_2=Вид от третьего лица 1; cam_3=Вид от третьего лица 2; custom6=Скрыть интерфейс\n" +
            "pause=Пауза; console=Консоль; custom17=Отладчик; quick_save=Быстрое сохранение; quick_load=Быстрая загрузка; screenshot=Скриншот; quit=Меню / выход\n" +
            "custom24=Быстрый удар ножом; custom21=Клавиша модов 21; custom25=Клавиша модов 25; xrr_tag=Метка для напарника (кооп); editor=Редактор (отладка)";

        // used when no mod has ui_keybinding.xml: group = actions, in the order of the table above
        const string BuiltinLayout =
            "kb_grp_direction:left,right,up,down;" +
            "kb_grp_movement:forward,back,lstrafe,rstrafe,llookout,rlookout,jump,crouch,accel,sprint_toggle,freelook;" +
            "kb_grp_weapons:wpn_1,wpn_2,wpn_3,wpn_4,wpn_5,wpn_6,wpn_next,next_slot,prev_slot,wpn_fire,wpn_zoom,custom22,wpn_func,wpn_firemode_next,wpn_firemode_prev,wpn_zoom_inc,custom13,custom19,custom15,safemode;" +
            "kb_grp_inventory:inventory,torch,show_detector,night_vision,custom14,cam_zoom_in,drop,quick_use_1,quick_use_2,quick_use_3,quick_use_4,cam_zoom_out;" +
            "kb_grp_pda:active_jobs,custom20,scores,custom7,custom8,custom9,custom10,custom11,custom12,custom16;" +
            "kb_grp_companions:custom18,custom1,custom2,custom3,custom4,custom5,custom23;" +
            "kb_grp_common:use,cam_1,cam_2,cam_3,custom6,pause,console,custom17,quick_save,quick_load,screenshot,quit;" +
            "kb_grp_mods:custom24,custom21,custom25";

        public static string ActionName(string exe) { string n; return ActionNames.TryGetValue(exe, out n) ? n : exe; }
        public static string GroupName(string g) { string n; return GroupNames.TryGetValue(g, out n) ? n : g; }

        // "kLMENU" (user.ltx) -> "LMENU"; "mouse1" stays; "none" / "" -> ""
        public static string NormKey(string raw)
        {
            if (raw == null) return "";
            string t = raw.Trim();
            if (t.Length == 0 || string.Equals(t, "none", StringComparison.OrdinalIgnoreCase)) return "";
            if (t.StartsWith("mouse", StringComparison.OrdinalIgnoreCase)) return t.ToLowerInvariant();
            if ((t[0] == 'k' || t[0] == 'K') && t.Length > 1) t = t.Substring(1);
            return t.ToUpperInvariant();
        }

        public static string GameValue(string name) { return name.StartsWith("mouse", StringComparison.OrdinalIgnoreCase) ? name.ToLowerInvariant() : "k" + name; }

        public static bool IsMouse(string name) { return name.StartsWith("mouse", StringComparison.OrdinalIgnoreCase); }

        public static string CodeToName(int code)
        {
            if (code <= 0) return "";
            string n;
            return Dik.TryGetValue(code, out n) ? n : "#" + code;
        }

        // -1 = not bound
        public static int NameToCode(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            int c;
            if (DikRev.TryGetValue(name, out c)) return c;
            if (name[0] == '#' && int.TryParse(name.Substring(1), out c)) return c;
            return -1;
        }

        public static string Label(string name)
        {
            if (string.IsNullOrEmpty(name)) return "—";
            string l;
            return Labels.TryGetValue(name, out l) ? l : name;
        }

        // Windows virtual-key code -> key name (DirectInput style); null = not a key we take
        public static string VkName(int vk)
        {
            switch (vk)
            {
                case 0x01: return "mouse1";
                case 0x02: return "mouse2";
                case 0x04: return "mouse3";
                case 0x05: return "mouse4";
                case 0x06: return "mouse5";
                case 0x08: return "BACK";
                case 0x09: return "TAB";
                case 0x0D: return "RETURN";
                case 0x13: return "PAUSE";
                case 0x14: return "CAPITAL";
                case 0x1B: return "ESCAPE";
                case 0x20: return "SPACE";
                case 0x21: return "PRIOR";
                case 0x22: return "NEXT";
                case 0x23: return "END";
                case 0x24: return "HOME";
                case 0x25: return "LEFT";
                case 0x26: return "UP";
                case 0x27: return "RIGHT";
                case 0x28: return "DOWN";
                case 0x2C: return "SYSRQ";
                case 0x2D: return "INSERT";
                case 0x2E: return "DELETE";
                case 0x5B: return "LWIN";
                case 0x5C: return "RWIN";
                case 0x5D: return "APPS";
                case 0x6A: return "MULTIPLY";
                case 0x6B: return "ADD";
                case 0x6D: return "SUBTRACT";
                case 0x6E: return "DECIMAL";
                case 0x6F: return "DIVIDE";
                case 0x90: return "NUMLOCK";
                case 0x91: return "SCROLL";
                case 0xA0: return "LSHIFT";
                case 0xA1: return "RSHIFT";
                case 0xA2: return "LCONTROL";
                case 0xA3: return "RCONTROL";
                case 0xA4: return "LMENU";
                case 0xA5: return "RMENU";
                case 0xBA: return "SEMICOLON";
                case 0xBB: return "EQUALS";
                case 0xBC: return "COMMA";
                case 0xBD: return "MINUS";
                case 0xBE: return "PERIOD";
                case 0xBF: return "SLASH";
                case 0xC0: return "GRAVE";
                case 0xDB: return "LBRACKET";
                case 0xDC: return "BACKSLASH";
                case 0xDD: return "RBRACKET";
                case 0xDE: return "APOSTROPHE";
            }
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "NUMPAD" + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x7B) return "F" + (vk - 0x6F);
            return null;
        }

        public static readonly int[] PollVks = BuildPollVks();
        static int[] BuildPollVks()
        {
            List<int> l = new List<int>();
            for (int v = 1; v < 256; v++) if (VkName(v) != null) l.Add(v);
            return l.ToArray();
        }

        // ------------------------------------------------------------ parsing
        static readonly Regex XmlItem = new Regex("<group\\s+name\\s*=\\s*\"([^\"]+)\"|<command\\b[^>]*?\\bexe\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
        static readonly Regex KeyBindId = new Regex("id\\s*=\\s*\"([^\"]+)\"\\s*,\\s*type\\s*=\\s*\"key_bind\"", RegexOptions.IgnoreCase);

        // {group, exe} in the order of the file; commented-out lines are skipped
        public static List<string[]> ParseKeybindingXml(string xml)
        {
            List<string[]> r = new List<string[]>();
            string t = Regex.Replace(xml, "<!--.*?-->", "", RegexOptions.Singleline);
            string grp = "";
            foreach (Match m in XmlItem.Matches(t))
            {
                if (m.Groups[1].Success) grp = m.Groups[1].Value;
                else r.Add(new string[] { grp, m.Groups[2].Value });
            }
            return r;
        }

        public static List<string[]> BuiltinList()
        {
            List<string[]> r = new List<string[]>();
            foreach (string g in BuiltinLayout.Split(';'))
            {
                int c = g.IndexOf(':');
                foreach (string a in g.Substring(c + 1).Split(',')) r.Add(new string[] { g.Substring(0, c), a });
            }
            return r;
        }

        public static void CollectKeyBindIds(string scriptText, HashSet<string> into)
        {
            if (scriptText.IndexOf("key_bind", StringComparison.OrdinalIgnoreCase) < 0) return;
            foreach (Match m in KeyBindId.Matches(scriptText)) into.Add(m.Groups[1].Value);
        }

        public static bool IsMcmKey(string path, HashSet<string> ids)
        {
            string last = path.Substring(path.LastIndexOf('/') + 1);
            if (ids.Contains(last)) return true;
            string l = last.ToLowerInvariant();
            if (l == "modifier" || l == "second_key" || l.EndsWith("_mod") || l.EndsWith("_mode")) return false;
            return l.EndsWith("_key");
        }

        // bind / bind_sec lines of user.ltx: action (lower case) -> key name; order = first appearance
        static void ParseBinds(string text, Dictionary<string, string> prim, Dictionary<string, string> sec, List<string> order)
        {
            foreach (string l in Coop.SplitLines(text))
            {
                string t = l.Trim();
                bool isSec = t.StartsWith("bind_sec ", StringComparison.Ordinal);
                if (!isSec && !t.StartsWith("bind ", StringComparison.Ordinal)) continue;
                string[] p = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2) continue;
                string id = p[1].ToLowerInvariant();
                string key = p.Length > 2 ? NormKey(p[2]) : "";
                Dictionary<string, string> d = isSec ? sec : prim;
                d[id] = key;
                if (order != null && !order.Contains(id)) order.Add(id);
            }
        }

        // entries of the [mcm] section: {path, value} in file order
        public static List<string[]> ParseMcm(string text) { return ParseSection(text, "mcm"); }

        public static List<string[]> ParseSection(string text, string section)
        {
            List<string[]> r = new List<string[]>();
            bool inMcm = false;
            foreach (string l in Coop.SplitLines(text))
            {
                string s = Coop.SectionOf(l);
                if (s != null) { inMcm = string.Equals(s, section, StringComparison.OrdinalIgnoreCase); continue; }
                if (!inMcm) continue;
                string k = Coop.KeyOf(l);
                if (k == null) continue;
                r.Add(new string[] { k, l.Substring(l.IndexOf('=') + 1).Trim() });
            }
            return r;
        }

        static string CleanText(string s)
        {
            s = Regex.Replace(s, "%c\\[[^\\]]*\\]", "");
            s = s.Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("\\n", " ");
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        static string McmName(string path, KeyInput inp)
        {
            string id = "ui_mcm_" + path.Replace('/', '_');
            string t = null;
            foreach (Dictionary<string, string> d in new Dictionary<string, string>[] { inp.Texts, inp.TextsEng })
            {
                if (d.TryGetValue(id + "_title", out t) || d.TryGetValue(id, out t)) break;
                t = null;
            }
            string seg = path.Substring(0, path.IndexOf('/') < 0 ? path.Length : path.IndexOf('/'));
            if (t == null) return path;
            t = CleanText(t);
            return t.Length == 0 ? path : t + " (" + seg + ")";
        }

        // ------------------------------------------------------------ the model
        static bool SameKey(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public static KeyModel Build(KeyInput inp)
        {
            KeyModel m = new KeyModel();
            Dictionary<string, string> own = new Dictionary<string, string>(), ownSec = new Dictionary<string, string>();
            Dictionary<string, string> host = new Dictionary<string, string>(), hostSec = new Dictionary<string, string>();
            List<string> ownOrder = new List<string>(), hostOrder = new List<string>();
            ParseBinds(inp.UserLtx, own, ownSec, ownOrder);
            m.HasHost = inp.HostBinds != null || inp.HostMcm != null;
            if (inp.HostBinds != null) ParseBinds(inp.HostBinds, host, hostSec, hostOrder);

            List<string[]> layout = inp.Xml != null ? ParseKeybindingXml(inp.Xml) : new List<string[]>();
            if (layout.Count == 0) layout = BuiltinList();
            HashSet<string> seen = new HashSet<string>();
            foreach (string[] it in layout)
            {
                string id = it[1].ToLowerInvariant();
                if (!seen.Add(id)) continue;
                AddGameRow(m, GroupName(it[0]), it[1], own, ownSec, host, hostSec);
            }
            foreach (string id in ownOrder) if (seen.Add(id)) AddGameRow(m, OtherGroup, id, own, ownSec, host, hostSec);
            foreach (string id in hostOrder) if (seen.Add(id)) AddGameRow(m, OtherGroup, id, own, ownSec, host, hostSec);
            // "Прочее" last (its rows came after the layout already, but the layout may mention it)

            Dictionary<string, string> mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] e in ParseMcm(inp.McmText)) mine[e[0]] = e[1];
            Dictionary<string, string> hostM = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (inp.HostMcm != null) foreach (string[] e in ParseMcm(inp.HostMcm)) hostM[e[0]] = e[1];
            List<string> paths = new List<string>(mine.Keys);
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                int code;
                if (!IsMcmKey(path, inp.KeyBindIds) || !int.TryParse(mine[path], out code)) continue;
                KeyRow r = new KeyRow();
                r.Mcm = true; r.Group = McmGroup; r.Id = path; r.Name = McmName(path, inp);
                r.Own = r.OrigOwn = CodeToName(code);
                string hv;
                if (hostM.TryGetValue(path, out hv)) { int hc; r.HostKnown = int.TryParse(hv, out hc); if (r.HostKnown) r.Host = CodeToName(hc); }
                FindModifier(path, mine, r);
                r.OrigMod = r.ModCode;
                string hmv; int hmi;
                if (r.ModPath.Length > 0 && hostM.TryGetValue(r.ModPath, out hmv) && int.TryParse(hmv, out hmi) && hmi >= 0 && hmi <= 3) r.HostMod = hmi;
                m.Rows.Add(r);
            }
            Recalc(m);
            return m;
        }

        static void AddGameRow(KeyModel m, string group, string exe, Dictionary<string, string> own, Dictionary<string, string> ownSec, Dictionary<string, string> host, Dictionary<string, string> hostSec)
        {
            string id = exe.ToLowerInvariant(), v;
            KeyRow r = new KeyRow();
            r.Group = group; r.Id = exe; r.Name = ActionName(exe);
            r.Own = r.OrigOwn = own.TryGetValue(id, out v) ? v : "";
            r.OwnSec = r.OrigSec = ownSec.TryGetValue(id, out v) ? v : "";
            if (m.HasHost) { r.HostKnown = true; r.Host = host.TryGetValue(id, out v) ? v : ""; r.HostSec = hostSec.TryGetValue(id, out v) ? v : ""; }
            m.Rows.Add(r);
        }

        // the modifier (0 none, 1 Shift, 2 Ctrl, 3 Alt) and the mode (0 press, 1 double tap, 2 hold) entries next to an MCM key; first name rule that exists wins
        static void FindModifier(string path, Dictionary<string, string> mcm, KeyRow r)
        {
            int sl = path.LastIndexOf('/');
            string dir = sl < 0 ? "" : path.Substring(0, sl + 1), last = path.Substring(sl + 1), v;
            List<string> cand = new List<string>(), modes = new List<string>();
            if (last.EndsWith("_key", StringComparison.OrdinalIgnoreCase))
            {
                string x = last.Substring(0, last.Length - 4);
                cand.Add(dir + x + "_mod"); modes.Add(dir + x + "_mode");
            }
            if (last.StartsWith("kb_", StringComparison.OrdinalIgnoreCase)) cand.Add(dir + "mk_" + last.Substring(3));
            cand.Add(dir + "modifier"); modes.Add(dir + "mode");
            foreach (string c in cand)
            {
                if (!mcm.TryGetValue(c, out v)) continue;
                int n;
                r.ModPath = c;
                if (int.TryParse(v, out n) && n >= 0 && n <= 3) r.ModCode = n; else r.ModUnknown = true;
                break;
            }
            foreach (string c in modes)
            {
                int n;
                if (mcm.TryGetValue(c, out v)) { if (int.TryParse(v, out n)) r.Mode = n; else r.Mode = 9; break; }
            }
        }

        public static string ModName(int mod) { return mod == 1 ? "Shift" : (mod == 2 ? "Ctrl" : (mod == 3 ? "Alt" : "")); }

        // "Alt+1", "Ctrl+F (2×)"
        public static string McmLabel(string key, int mod, int mode, bool withMode)
        {
            string s = Label(key);
            if (key.Length > 0 && mod != 0) s = ModName(mod) + "+" + s;
            if (withMode && key.Length > 0) s += mode == 1 ? " (2×)" : (mode != 0 ? " (удерж.)" : "");
            return s;
        }

        static string EntryKey(KeyRow r, string name) { return (r.Mcm ? r.ModCode : 0) + ":" + name; }

        static string EntryLabel(KeyRow r, string name) { return r.Mcm ? McmLabel(name, r.ModCode, 0, false) : Label(name); }

        static string Seg(KeyRow r) { int i = r.Id.IndexOf('/'); return i < 0 ? r.Id : r.Id.Substring(0, i); }

        // true = the two entries on one key can hardly be a real clash (special mode, unknown modifier, two contexts of one mod)
        static bool Soft(KeyRow a, KeyRow b)
        {
            if (a.Mcm && (a.Mode != 0 || a.ModUnknown)) return true;
            if (b.Mcm && (b.Mode != 0 || b.ModUnknown)) return true;
            return a.Mcm && b.Mcm && string.Equals(Seg(a), Seg(b), StringComparison.OrdinalIgnoreCase);
        }

        // flags and notes: one key on two actions, at least one of them MCM
        public static void Recalc(KeyModel m)
        {
            Dictionary<string, List<KeyRow>> byKey = new Dictionary<string, List<KeyRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyRow r in m.Rows)
            {
                r.Flag = ' '; r.Note = "";
                if (r.Own.Length > 0) Add(byKey, EntryKey(r, r.Own), r);
                if (!r.Mcm && r.OwnSec.Length > 0) Add(byKey, EntryKey(r, r.OwnSec), r);
            }
            int hard = 0, soft = 0;
            foreach (KeyValuePair<string, List<KeyRow>> kv in byKey)
            {
                List<KeyRow> l = kv.Value;
                bool anyMcm = false, anyHard = false;
                foreach (KeyRow r in l) if (r.Mcm) anyMcm = true;
                if (l.Count < 2 || !anyMcm) continue;
                foreach (KeyRow r in l)
                {
                    bool hardForR = false;
                    foreach (KeyRow o in l)
                    {
                        if (o == r) continue;
                        if (!Soft(r, o)) hardForR = true;
                    }
                    if (hardForR) { r.Flag = '!'; anyHard = true; }
                    else if (r.Flag != '!') r.Flag = '?';
                    string others = "";
                    foreach (KeyRow o in l) if (o != r) others += (others.Length > 0 ? "; " : "") + o.Name;
                    r.Note = EntryLabel(r, kv.Key.Substring(kv.Key.IndexOf(':') + 1)) + " — так же у: " + others + (hardForR ? "" : " (возможно, не конфликт: особый режим или разные части одного мода)");
                }
                if (anyHard) hard++; else soft++;
            }
            m.Conflicts = hard; m.Possible = soft;
        }

        static void Add(Dictionary<string, List<KeyRow>> d, string key, KeyRow r)
        {
            List<KeyRow> l;
            if (!d.TryGetValue(key, out l)) { l = new List<KeyRow>(); d[key] = l; }
            if (!l.Contains(r)) l.Add(r);
        }

        // one line per conflicting key: "Левый Alt: Клавиша модов 21 | Автолутер"; maybe-conflicts end with "(?)"
        public static List<string> ConflictList(KeyModel m)
        {
            Dictionary<string, List<KeyRow>> byKey = new Dictionary<string, List<KeyRow>>(StringComparer.OrdinalIgnoreCase);
            List<string> keys = new List<string>();
            foreach (KeyRow r in m.Rows)
            {
                if (r.Flag == ' ') continue;
                foreach (string n in new string[] { r.Own, r.Mcm ? "" : r.OwnSec })
                {
                    if (n.Length == 0) continue;
                    string k = EntryKey(r, n);
                    if (!byKey.ContainsKey(k)) { byKey[k] = new List<KeyRow>(); keys.Add(k); }
                    if (!byKey[k].Contains(r)) byKey[k].Add(r);
                }
            }
            List<string> res = new List<string>();
            foreach (string k in keys)
            {
                List<KeyRow> l = byKey[k];
                if (l.Count < 2) continue;
                bool hard = false;
                string names = "";
                foreach (KeyRow r in l) { if (r.Flag == '!') hard = true; names += (names.Length > 0 ? " | " : "") + r.Name; }
                res.Add(EntryLabel(l[0], k.Substring(k.IndexOf(':') + 1)) + ": " + names + (hard ? "" : " (?)"));
            }
            return res;
        }

        // ------------------------------------------------------------ editing (in memory)
        // key "" = clear. A game key goes to one action only: it is taken away from the others. Returns what to tell the player ("" = nothing)
        public static string SetKey(KeyModel m, KeyRow r, bool second, string key)
        {
            string msg = "";
            if (r.Mcm)
            {
                if (second) return "У клавиши MCM нет второй клавиши";
                r.Own = key;
                Recalc(m);
                return "";
            }
            if (key.Length > 0)
            {
                // the same key in the other slot of this very action: nothing to move
                if (second && SameKey(r.Own, key)) return "Эта клавиша уже основная у «" + r.Name + "»";
                if (!second && SameKey(r.OwnSec, key)) return "Эта клавиша уже вторая у «" + r.Name + "»";
                foreach (KeyRow o in m.Rows)
                {
                    if (o.Mcm) continue;
                    bool selfPrim = o == r && !second, selfSec = o == r && second;
                    if (!selfPrim && SameKey(o.Own, key)) { o.Own = ""; msg += (msg.Length > 0 ? "; " : "") + "Клавиша " + Label(key) + " была у «" + o.Name + "» — там она снимется"; }
                    if (!selfSec && SameKey(o.OwnSec, key)) { o.OwnSec = ""; msg += (msg.Length > 0 ? "; " : "") + "Клавиша " + Label(key) + " была у «" + o.Name + "» (вторая) — там она снимется"; }
                }
            }
            if (second) r.OwnSec = key; else r.Own = key;
            Recalc(m);
            return msg;
        }

        public static bool DiffersFromHost(KeyRow r)
        {
            if (!r.HostKnown) return false;
            if (r.Mcm) return !SameKey(r.Own, r.Host) || (r.HostMod >= 0 && r.ModPath.Length > 0 && r.HostMod != r.ModCode);
            return !SameKey(r.Own, r.Host) || !SameKey(r.OwnSec, r.HostSec);
        }

        public static string TakeHost(KeyModel m, KeyRow r)
        {
            if (!r.HostKnown) return "В файле хоста для этой клавиши ничего нет";
            if (r.Mcm && r.HostMod >= 0 && r.ModPath.Length > 0) r.ModCode = r.HostMod;   // the host's file has the modifier too; otherwise the own one stays
            string a = SetKey(m, r, false, r.Host);
            string b = r.Mcm ? "" : SetKey(m, r, true, r.HostSec);
            return a.Length > 0 && b.Length > 0 ? a + "; " + b : a + b;
        }

        public static string TakeAll(KeyModel m, out int count)
        {
            count = 0;
            string msg = "";
            foreach (KeyRow r in m.Rows)
            {
                if (!DiffersFromHost(r)) continue;
                count++;
                string s = TakeHost(m, r);
                if (s.Length > 0) msg = s;
            }
            return msg;
        }

        public static int ChangedCount(KeyModel m)
        {
            int n = 0;
            foreach (KeyRow r in m.Rows) if (r.Changed) n++;
            return n;
        }

        public static string KeyText(KeyRow r, bool useHost)
        {
            string a = useHost ? r.Host : r.Own, b = useHost ? r.HostSec : r.OwnSec;
            if (useHost && !r.HostKnown) return "?";
            if (r.Mcm) return McmLabel(a, useHost && r.HostMod >= 0 ? r.HostMod : r.ModCode, r.Mode, !useHost);
            return b.Length > 0 ? Label(a) + " / " + Label(b) : Label(a);
        }

        // «Name»: Old -> New for every changed row
        public static List<string> Describe(KeyModel m)
        {
            List<string> l = new List<string>();
            foreach (KeyRow r in m.Rows)
            {
                if (!r.Changed) continue;
                string was = r.Mcm ? McmLabel(r.OrigOwn, r.OrigMod, r.Mode, true) : (r.OrigSec.Length == 0 ? Label(r.OrigOwn) : Label(r.OrigOwn) + " / " + Label(r.OrigSec));
                l.Add(r.Name + ": " + was + " → " + KeyText(r, false));
            }
            return l;
        }

        // after a successful save the current state is the new starting point
        public static void MarkSaved(KeyModel m)
        {
            foreach (KeyRow r in m.Rows) { r.OrigOwn = r.Own; r.OrigSec = r.OwnSec; r.OrigMod = r.ModCode; }
        }

        // ------------------------------------------------------------ writing (pure: text in, text out)
        // only the lines of changed rows are touched; line endings and every other line stay as they were
        public static string ApplyUserLtx(string text, KeyModel m)
        {
            string eol = Coop.DomEol(text);
            List<string> lines = new List<string>(), eols = new List<string>();
            Coop.SplitKeep(text, lines, eols);
            foreach (KeyRow r in m.Rows)
            {
                if (r.Mcm || !r.Changed) continue;
                if (r.Own != r.OrigOwn) SetBindLine(lines, eols, "bind", r.Id, r.Own, eol);
                if (r.OwnSec != r.OrigSec) SetBindLine(lines, eols, "bind_sec", r.Id, r.OwnSec, eol);
            }
            return Coop.Compose(lines, eols);
        }

        static void SetBindLine(List<string> lines, List<string> eols, string prefix, string id, string key, string eol)
        {
            string want = (prefix + " " + id).ToLowerInvariant();
            int hit = -1, last = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!Coop.IsBind(lines[i])) continue;
                last = i;
                if (hit < 0 && Coop.BindId(lines[i]) == want) hit = i;
            }
            if (key.Length == 0)
            {
                if (hit >= 0) { lines.RemoveAt(hit); eols.RemoveAt(hit); }
                return;
            }
            string nl = prefix + " " + id + " " + GameValue(key);
            if (hit >= 0) lines[hit] = nl;
            else Coop.InsertLine(lines, eols, last >= 0 ? last + 1 : lines.Count, nl, eol);
        }

        // only the value after "=" of the changed MCM rows; the spacing stays. problems: rows whose line was not found
        public static string ApplyMcm(string text, KeyModel m, List<string> problems)
        {
            List<string> lines = new List<string>(), eols = new List<string>();
            Coop.SplitKeep(text, lines, eols);
            foreach (KeyRow r in m.Rows)
            {
                if (!r.Mcm || !r.Changed) continue;
                if (r.Own != r.OrigOwn)
                {
                    int code = NameToCode(r.Own);
                    if (!SetMcmValue(lines, r.Id, code > 0 ? code.ToString() : "-1") && problems != null) problems.Add(r.Id);
                }
                if (r.ModCode != r.OrigMod && r.ModPath.Length > 0)
                {
                    if (!SetMcmValue(lines, r.ModPath, r.ModCode.ToString()) && problems != null) problems.Add(r.ModPath);
                }
            }
            return Coop.Compose(lines, eols);
        }

        // the value after "=" of one entry of the [mcm] section; the spacing around it stays
        static bool SetMcmValue(List<string> lines, string path, string val) { return SetIniValue(lines, "mcm", path, val); }

        internal static bool SetIniValue(List<string> lines, string section, string path, string val)
        {
            bool inMcm = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string s = Coop.SectionOf(lines[i]);
                if (s != null) { inMcm = string.Equals(s, section, StringComparison.OrdinalIgnoreCase); continue; }
                if (!inMcm) continue;
                string k = Coop.KeyOf(lines[i]);
                if (k == null || !string.Equals(k, path, StringComparison.OrdinalIgnoreCase)) continue;
                string line = lines[i], after = line.Substring(line.IndexOf('=') + 1);
                int a = 0, b = after.Length;
                while (a < b && char.IsWhiteSpace(after[a])) a++;
                while (b > a && char.IsWhiteSpace(after[b - 1])) b--;
                lines[i] = line.Substring(0, line.IndexOf('=') + 1) + after.Substring(0, a) + val + after.Substring(b);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------ reading the real files (read only)
        public static string ReadLatin(string path) { return Coop.Latin.GetString(File.ReadAllBytes(path)); }

        // enabled mods of the profile, highest priority first (the first line of MO2's modlist.txt)
        public static List<string> EnabledMods(string modlistFile)
        {
            List<string> r = new List<string>();
            if (!File.Exists(modlistFile)) return r;
            foreach (string l in File.ReadAllLines(modlistFile, Encoding.UTF8))
            {
                string t = l.TrimEnd();
                if (t.Length > 1 && t[0] == '+') r.Add(t.Substring(1));
            }
            return r;
        }

        // keybinds/user_binds.txt and keybinds/mcm_keys.txt of a build file; false = the file has no keys
        public static bool HostFromZip(string zip, out string binds, out string mcm)
        {
            binds = null; mcm = null;
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zip))
                {
                    binds = ReadEntry(z, "keybinds/user_binds.txt");
                    mcm = ReadEntry(z, "keybinds/mcm_keys.txt");
                }
            }
            catch (Exception) { binds = null; mcm = null; }
            return binds != null || mcm != null;
        }

        static string ReadEntry(ZipArchive z, string name)
        {
            ZipArchiveEntry e = z.GetEntry(name);
            if (e == null) return null;
            using (Stream s = e.Open()) using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return Coop.Latin.GetString(ms.ToArray());
            }
        }

        static readonly Regex McmString = new Regex("<string\\s+id\\s*=\\s*\"(ui_mcm_[^\"]+)\"\\s*>\\s*<text>(.*?)</text>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        static void ScanTexts(string gamma, List<string> mods, string lang, HashSet<string> wanted, Dictionary<string, string> into)
        {
            foreach (string mod in mods)
            {
                string dir = Path.Combine(gamma, @"mods\" + mod + @"\gamedata\configs\text\" + lang);
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.xml"); } catch (Exception) { continue; }
                foreach (string f in files)
                {
                    string t;
                    try
                    {
                        byte[] b = File.ReadAllBytes(f);
                        string head = Coop.Latin.GetString(b, 0, Math.Min(b.Length, 120)).ToLowerInvariant();
                        t = (head.Contains("utf-8") ? new UTF8Encoding(false) : Encoding.GetEncoding(1251)).GetString(b);
                    }
                    catch (Exception) { continue; }
                    if (t.IndexOf("ui_mcm_", StringComparison.Ordinal) < 0) continue;
                    foreach (Match mt in McmString.Matches(t))
                    {
                        string id = mt.Groups[1].Value;
                        if (wanted.Contains(id) && !into.ContainsKey(id)) into[id] = mt.Groups[2].Value;
                    }
                }
            }
        }

        // reads the game folder (nothing is written). hostZip = a build file with keybinds/ inside, or null
        public static KeyModel Load(string root, string modlistFile, string hostZip)
        {
            string gamma = Path.Combine(root, "GAMMA"), anomaly = Path.Combine(root, "ANOMALY");
            KeyInput inp = new KeyInput();
            string user = Path.Combine(anomaly, @"appdata\user.ltx");
            if (File.Exists(user)) inp.UserLtx = ReadLatin(user);
            string af = Coop.FindMcmFile(gamma, anomaly, modlistFile);
            if (af != null) inp.McmText = ReadLatin(af);
            List<string> mods = EnabledMods(modlistFile);
            foreach (string mod in mods)
            {
                string x = Path.Combine(gamma, @"mods\" + mod + @"\gamedata\configs\ui\ui_keybinding.xml");
                if (File.Exists(x)) { inp.Xml = ReadLatin(x); break; }
            }
            foreach (string mod in mods)
            {
                string sd = Path.Combine(gamma, @"mods\" + mod + @"\gamedata\scripts");
                if (!Directory.Exists(sd)) continue;
                string[] files;
                try { files = Directory.GetFiles(sd, "*.script"); } catch (Exception) { continue; }
                foreach (string f in files)
                {
                    try { CollectKeyBindIds(ReadLatin(f), inp.KeyBindIds); } catch (Exception) { }
                }
            }
            HashSet<string> wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] e in ParseMcm(inp.McmText))
            {
                int c;
                if (!IsMcmKey(e[0], inp.KeyBindIds) || !int.TryParse(e[1], out c)) continue;
                string id = "ui_mcm_" + e[0].Replace('/', '_');
                wanted.Add(id); wanted.Add(id + "_title");
            }
            ScanTexts(gamma, mods, "rus", wanted, inp.Texts);
            ScanTexts(gamma, mods, "eng", wanted, inp.TextsEng);
            string hb, hm;
            if (hostZip != null && HostFromZip(hostZip, out hb, out hm)) { inp.HostBinds = hb; inp.HostMcm = hm; }
            KeyModel m = Build(inp);
            m.UserPath = user; m.McmPath = af ?? "";
            return m;
        }

        // sample data for the simulation screens (no files)
        public static KeyModel Demo()
        {
            KeyInput inp = new KeyInput();
            inp.UserLtx = "bind forward kW\r\nbind back kS\r\nbind custom21 kLMENU\r\nbind custom23 kJ\r\nbind inventory kI\r\nbind_sec inventory kTAB\r\nbind wpn_fire mouse1\r\n";
            inp.McmText = "[mcm]\r\n        auto_looter/looter_key           = 56\r\n        pda_taskboard/taskboard_key      = 36\r\n        fftd/gen/squad_tp_bind           = -1\r\n";
            inp.KeyBindIds.Add("squad_tp_bind");
            inp.Texts["ui_mcm_auto_looter_looter_key"] = "Автолутер: клавиша";
            inp.HostBinds = "bind forward kW\nbind back kS\nbind custom21 kF8\nbind custom23 kJ\nbind inventory kI\nbind_sec inventory kTAB\nbind wpn_fire mouse1\n";
            inp.HostMcm = "[mcm]\nauto_looter/looter_key = 41\npda_taskboard/taskboard_key = 36\n";
            return Build(inp);
        }
    }
}
