using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GammaCoop
{
    // one line of the graphics screen: an engine console command of user.ltx (and, if the game menu has it, an entry of axr_options.ltx)
    public class GfxRow
    {
        public string Cmd = "", Name = "", Load = "низкая";
        public bool Preset;                       // changed by the presets 1..4 (false = personal: screen, vsync, fps, fov, motion blur)
        public bool Num;                          // numeric values (compared as numbers, "1." == "1")
        public List<string> Vals = new List<string>();   // what ←/→ walks through, in the order of the screen
        public string Cur = "", Orig = "";        // raw values as in the files; "" = the line is not in user.ltx
        public string OptPath = "", OptType = ""; // the game menu option for this command: "video/advanced/detail_density", "check"
        public bool InAxr;                        // that entry exists in the [options] of the axr file
        public string AxrVal = "";                // its value now
        public string Native = "";                // vid_mode only
        public bool Changed { get { return !Graphics.SameVal(this, Cur, Orig); } }
        public string Label(string v) { return Graphics.LabelOf(this, v); }
    }

    public class GfxHw
    {
        public string Gpu = "", Cpu = "", Native = "";
        public double VramGb = -1;                // < 0 = not known
        public int RamGb, Hz;                     // 0 = not known
    }

    public class GfxModel
    {
        public List<GfxRow> Rows = new List<GfxRow>();
        public GfxHw Hw = new GfxHw();
        public string UserPath = "", AxrPath = "";
        public int Reco = 1;                      // recommended preset 0..3
        public bool HwKnown;
    }

    // everything Build needs as plain text (so that it can be tested without a game folder)
    public class GfxInput
    {
        public string UserLtx = "", AxrText = "", Script = "";   // Script = ui_options.script of the winning mod, "" = none
        public GfxHw Hw = new GfxHw();
        public List<string> Modes = new List<string>();          // "2560x1440", ...
    }

    // one option of the game's options menu (ui_options.script)
    public class GfxOpt
    {
        public string Path = "", Id = "", Cmd = "", Type = "", Min = "", Max = "";
    }

    public static class Graphics
    {
        public static readonly string[] PresetNames = { "Слабый", "Средний", "Высокий", "Ультра" };

        // cmd | name | load | presets 1..4 (no presets = personal row)
        static readonly string[][] Defs = {
            new string[] { "vid_mode", "Разрешение", "низкая" },
            new string[] { "rs_screenmode", "Режим экрана", "низкая" },
            new string[] { "rs_v_sync", "Вертикальная синхронизация", "низкая" },
            new string[] { "r__framelimit", "Ограничение FPS", "низкая" },
            new string[] { "fov", "Поле зрения (FOV)", "низкая" },
            new string[] { "r2_mblur_enabled", "Размытие в движении", "низкая" },
            new string[] { "rs_vis_distance", "Дальность прорисовки", "высокая", "0.6", "0.8", "1.0", "1.3" },
            new string[] { "r__geometry_lod", "Детализация объектов", "средняя", "0.75", "1.0", "1.25", "1.5" },
            new string[] { "texture_lod", "Качество текстур", "низкая", "1", "0", "0", "0" },
            new string[] { "r__tf_aniso", "Анизотропная фильтрация", "низкая", "4", "8", "16", "16" },
            new string[] { "r__detail_density", "Густота травы", "высокая", "0.8", "0.6", "0.45", "0.3" },
            new string[] { "r__detail_radius", "Дальность травы", "высокая", "40", "60", "90", "110" },
            new string[] { "r__enable_grass_shadow", "Тени от травы", "высокая", "off", "off", "off", "on" },
            new string[] { "r2_sun_quality", "Качество теней солнца", "высокая", "st_opt_low", "st_opt_medium", "st_opt_high", "st_opt_ultra" },
            new string[] { "r2_sunshafts_mode", "Солнечные лучи", "средняя", "off", "screen_space", "volumetric", "combined" },
            new string[] { "r2_sunshafts_quality", "Качество лучей", "средняя", "st_opt_low", "st_opt_low", "st_opt_medium", "st_opt_high" },
            new string[] { "r2_volumetric_lights", "Объёмный свет", "средняя", "off", "on", "on", "on" },
            new string[] { "r3_volumetric_smoke", "Объёмный дым", "средняя", "off", "off", "on", "on" },
            new string[] { "r3_dynamic_wet_surfaces", "Мокрые поверхности", "низкая", "off", "on", "on", "on" },
            new string[] { "r2_soft_particles", "Мягкие частицы", "низкая", "off", "on", "on", "on" },
            new string[] { "r2_steep_parallax", "Рельеф поверхностей", "низкая", "off", "off", "on", "on" },
            new string[] { "r2_smaa", "Сглаживание (SMAA)", "средняя", "off", "low", "medium", "high" } };

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------ values
        static bool IsMask(string cmd)
        {
            switch (cmd)
            {
                case "rs_v_sync": case "r2_mblur_enabled": case "r__enable_grass_shadow": case "r2_volumetric_lights": case "r3_volumetric_smoke":
                case "r3_dynamic_wet_surfaces": case "r2_soft_particles": case "r2_steep_parallax": return true;
            }
            return false;
        }

        public static bool TryNum(string s, out double d) { return double.TryParse(s, NumberStyles.Float, Inv, out d); }

        public static string FmtNum(double d) { return Math.Round(d, 4).ToString("0.####", Inv); }

        // on/off for the masks, trimmed text for the rest
        static string Norm(GfxRow r, string v)
        {
            v = v == null ? "" : v.Trim();
            if (IsMask(r.Cmd))
            {
                string l = v.ToLowerInvariant();
                if (l == "1" || l == "true" || l == "on") return "on";
                if (l == "0" || l == "false" || l == "off") return "off";
            }
            return v;
        }

        public static bool SameVal(GfxRow r, string a, string b)
        {
            a = Norm(r, a); b = Norm(r, b);
            double x, y;
            if (r.Num && TryNum(a, out x) && TryNum(b, out y)) return Math.Abs(x - y) < 1e-6;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static int IndexOfVal(GfxRow r, string v)
        {
            for (int i = 0; i < r.Vals.Count; i++) if (SameVal(r, r.Vals[i], v)) return i;
            return -1;
        }

        // grass density is inverted in the engine: 0.04 = the most grass (100 %), 1.0 = none (0 %)
        public static int DensityPct(double raw)
        {
            int p = (int)Math.Round((1.0 - raw) / 0.96 * 100.0);
            return Math.Max(0, Math.Min(100, p));
        }

        public static double DensityRaw(int pct) { return Math.Round(1.0 - 0.96 * pct / 100.0, 3); }

        static string Pick(string v, string pairs)
        {
            foreach (string p in pairs.Split(';'))
            {
                int e = p.IndexOf('=');
                if (p.Substring(0, e) == v) return p.Substring(e + 1);
            }
            return v;
        }

        public static string LabelOf(GfxRow r, string v)
        {
            v = Norm(r, v);
            if (v.Length == 0) return "не задано";
            double d;
            switch (r.Cmd)
            {
                case "vid_mode": return r.Native.Length > 0 && string.Equals(v, r.Native, StringComparison.OrdinalIgnoreCase) ? v + " (родное)" : v;
                case "rs_screenmode": return Pick(v, "fullscreen=Полный экран;borderless=Без рамки;windowed=В окне");
                case "r__framelimit": return TryNum(v, out d) && d == 0 ? "Нет" : (TryNum(v, out d) ? FmtNum(d) : v);
                case "texture_lod": return Pick(v, "0=Максимум;1=Высокое;2=Среднее;3=Низкое;4=Минимум");
                case "r__tf_aniso": return TryNum(v, out d) ? FmtNum(d) + "x" : v;
                case "r__detail_density": return TryNum(v, out d) ? DensityPct(d) + "%" : v;
                case "r2_sun_quality": return Pick(v, "st_opt_low=Низкое;st_opt_medium=Среднее;st_opt_high=Высокое;st_opt_ultra=Ультра;st_opt_extreme=Экстрим");
                case "r2_sunshafts_mode": return Pick(v, "off=Выкл;volumetric=Объёмные;screen_space=Экранные;combined=Оба вида");
                case "r2_sunshafts_quality": return Pick(v, "st_opt_low=Низкое;st_opt_medium=Среднее;st_opt_high=Высокое");
                case "r2_smaa": return Pick(v, "off=Выкл;low=Низкое;medium=Среднее;high=Высокое;ultra=Ультра");
            }
            if (IsMask(r.Cmd)) return v == "on" ? "Вкл" : (v == "off" ? "Выкл" : v);
            return r.Num && TryNum(v, out d) ? FmtNum(d) : v;
        }

        static List<string> Steps(double from, double to, double step)
        {
            List<string> l = new List<string>();
            int n = (int)Math.Round((to - from) / step);
            for (int i = 0; i <= n; i++) l.Add(FmtNum(from + i * step));
            return l;
        }

        static List<string> ValsFor(string cmd, GfxInput inp, Dictionary<string, GfxOpt> byCmd)
        {
            List<string> l = new List<string>();
            switch (cmd)
            {
                case "vid_mode": l.AddRange(inp.Modes); break;
                case "rs_screenmode": l.AddRange(new string[] { "fullscreen", "borderless", "windowed" }); break;
                case "r__framelimit":
                    {
                        List<int> hz = new List<int>(new int[] { 0, 60, 75, 120, 144, 165, 240 });
                        if (inp.Hw.Hz > 0 && !hz.Contains(inp.Hw.Hz)) hz.Add(inp.Hw.Hz);
                        hz.Sort();
                        foreach (int h in hz) l.Add(h.ToString(Inv));
                        break;
                    }
                case "fov":
                    {
                        double mn = 5, mx = 150, t;
                        GfxOpt o;
                        if (byCmd.TryGetValue("fov", out o))
                        {
                            if (TryNum(o.Min, out t)) mn = t;
                            if (TryNum(o.Max, out t)) mx = t;
                        }
                        double a = Math.Ceiling(mn / 5) * 5;
                        for (double f = a; f <= mx + 1e-9; f += 5) l.Add(FmtNum(f));
                        break;
                    }
                case "rs_vis_distance": l = Steps(0.4, 1.5, 0.1); break;
                case "r__geometry_lod": l = Steps(0.1, 1.5, 0.05); break;
                case "texture_lod": l = Steps(0, 4, 1); break;
                case "r__tf_aniso": l.AddRange(new string[] { "1", "2", "4", "8", "16" }); break;
                case "r__detail_density":
                    {
                        l.Add("1");
                        for (int i = 19; i >= 1; i--) l.Add(FmtNum(i * 0.05));
                        l.Add("0.04");
                        break;
                    }
                case "r__detail_radius": l = Steps(10, 250, 10); break;
                case "r2_sun_quality": l.AddRange(new string[] { "st_opt_low", "st_opt_medium", "st_opt_high", "st_opt_ultra", "st_opt_extreme" }); break;
                case "r2_sunshafts_mode": l.AddRange(new string[] { "off", "volumetric", "screen_space", "combined" }); break;
                case "r2_sunshafts_quality": l.AddRange(new string[] { "st_opt_low", "st_opt_medium", "st_opt_high" }); break;
                case "r2_smaa": l.AddRange(new string[] { "off", "low", "medium", "high", "ultra" }); break;
                default: l.AddRange(new string[] { "on", "off" }); break;     // the masks
            }
            return l;
        }

        static bool IsNumCmd(string cmd)
        {
            switch (cmd)
            {
                case "r__framelimit": case "fov": case "rs_vis_distance": case "r__geometry_lod": case "texture_lod": case "r__tf_aniso": case "r__detail_density": case "r__detail_radius": return true;
            }
            return false;
        }

        // the current value goes into the list too (a value of the old menu that the screen would not offer itself)
        static void EnsureVal(GfxRow r)
        {
            if (r.Cur.Length == 0 || IndexOfVal(r, r.Cur) >= 0) return;
            double c;
            if (r.Num && TryNum(Norm(r, r.Cur), out c) && r.Vals.Count > 1)
            {
                double first, last;
                TryNum(r.Vals[0], out first); TryNum(r.Vals[r.Vals.Count - 1], out last);
                bool asc = first <= last;
                int at = r.Vals.Count;
                for (int i = 0; i < r.Vals.Count; i++)
                {
                    double v;
                    if (TryNum(r.Vals[i], out v) && (asc ? v > c : v < c)) { at = i; break; }
                }
                r.Vals.Insert(at, FmtNum(c));
            }
            else r.Vals.Add(Norm(r, r.Cur));
        }

        // ------------------------------------------------------------ ui_options.script
        static readonly Regex OptTok = new Regex("\\bgr\\s*=\\s*\\{|\\{|\\}|\\bid\\s*=\\s*\"([^\"]*)\"|\\bcmd\\s*=\\s*\"([^\"]*)\"|\\btype\\s*=\\s*\"([^\"]*)\"|\\bmin\\s*=\\s*(-?[0-9.]+)|\\bmax\\s*=\\s*(-?[0-9.]+)|\"[^\"]*\"", RegexOptions.Singleline);

        class OFrame { public string Id, Cmd = "", Type = "", Min = "", Max = ""; public bool Gr; }

        // the options table of the script: path (group/subgroup/id), cmd and type of every option. Groups are the entries that have "gr={...}"
        public static List<GfxOpt> ParseOptions(string script)
        {
            List<GfxOpt> res = new List<GfxOpt>();
            if (script == null || script.Length == 0) return res;
            int a = script.IndexOf("function init_opt_base", StringComparison.Ordinal);
            if (a < 0) a = 0;
            int b = script.IndexOf("function init_opt_coder", a, StringComparison.Ordinal);
            string t = script.Substring(a, (b < 0 ? script.Length : b) - a);
            t = Regex.Replace(t, "--\\[\\[.*?\\]\\]", "", RegexOptions.Singleline);
            t = Regex.Replace(t, "--[^\r\n]*", "");
            List<OFrame> st = new List<OFrame>();
            foreach (Match m in OptTok.Matches(t))
            {
                string s = m.Value;
                if (s == "{") st.Add(new OFrame());
                else if (s[0] == 'g' && s.EndsWith("{")) { if (st.Count > 0) st[st.Count - 1].Gr = true; st.Add(new OFrame()); }
                else if (s == "}")
                {
                    if (st.Count == 0) continue;
                    OFrame f = st[st.Count - 1];
                    st.RemoveAt(st.Count - 1);
                    if (f.Id == null || f.Gr) continue;
                    GfxOpt o = new GfxOpt();
                    string path = "";
                    foreach (OFrame p in st) if (p.Gr && p.Id != null) path += p.Id + "/";
                    o.Path = path + f.Id; o.Id = f.Id; o.Cmd = f.Cmd; o.Type = f.Type; o.Min = f.Min; o.Max = f.Max;
                    res.Add(o);
                }
                else if (st.Count == 0) continue;
                else if (m.Groups[1].Success) st[st.Count - 1].Id = m.Groups[1].Value;
                else if (m.Groups[2].Success) st[st.Count - 1].Cmd = m.Groups[2].Value;
                else if (m.Groups[3].Success) st[st.Count - 1].Type = m.Groups[3].Value;
                else if (m.Groups[4].Success) st[st.Count - 1].Min = m.Groups[4].Value;
                else if (m.Groups[5].Success) st[st.Count - 1].Max = m.Groups[5].Value;
            }
            return res;
        }

        // first word of a user.ltx line -> the rest
        static Dictionary<string, string> ParseUser(string text)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in Coop.SplitLines(text))
            {
                string t = l.Trim();
                if (t.Length == 0 || t[0] == ';' || t.StartsWith("//")) continue;
                int sp = 0;
                while (sp < t.Length && t[sp] != ' ' && t[sp] != '\t') sp++;
                string k = t.Substring(0, sp);
                if (!d.ContainsKey(k)) d[k] = t.Substring(sp).Trim();
            }
            return d;
        }

        // ------------------------------------------------------------ the model
        public static GfxModel Build(GfxInput inp)
        {
            GfxModel m = new GfxModel();
            m.Hw = inp.Hw;
            m.HwKnown = inp.Hw.Gpu.Length > 0 && inp.Hw.VramGb >= 0 && inp.Hw.RamGb > 0;
            m.Reco = m.HwKnown ? Recommend(inp.Hw.VramGb, inp.Hw.RamGb) : 1;
            Dictionary<string, string> user = ParseUser(inp.UserLtx);
            Dictionary<string, GfxOpt> byCmd = new Dictionary<string, GfxOpt>(StringComparer.OrdinalIgnoreCase);
            GfxOpt screen = null;
            foreach (GfxOpt o in ParseOptions(inp.Script))
            {
                if (!o.Path.StartsWith("video/", StringComparison.Ordinal)) continue;
                if (o.Cmd.Length > 0 && !byCmd.ContainsKey(o.Cmd)) byCmd[o.Cmd] = o;
                if (o.Id == "screen_mode" && screen == null) screen = o;      // no cmd: the menu runs "rs_screenmode ..." itself, the value is 1/2/3
            }
            Dictionary<string, string> axr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] e in Keys.ParseSection(inp.AxrText, "options")) axr[e[0]] = e[1];
            foreach (string[] d in Defs)
            {
                GfxRow r = new GfxRow();
                r.Cmd = d[0]; r.Name = d[1]; r.Load = d[2]; r.Preset = d.Length > 3; r.Num = IsNumCmd(d[0]);
                string v;
                r.Cur = r.Orig = user.TryGetValue(r.Cmd, out v) ? Norm(r, v) : "";
                if (r.Cmd == "vid_mode") r.Native = inp.Hw.Native;
                r.Vals = ValsFor(r.Cmd, inp, byCmd);
                EnsureVal(r);
                GfxOpt o;
                if (byCmd.TryGetValue(r.Cmd, out o)) { r.OptPath = o.Path; r.OptType = o.Type; }
                else if (r.Cmd == "rs_screenmode" && screen != null) { r.OptPath = screen.Path; r.OptType = "screenmode"; }
                if (r.OptPath.Length > 0 && axr.TryGetValue(r.OptPath, out v)) { r.InAxr = true; r.AxrVal = v; }
                m.Rows.Add(r);
            }
            return m;
        }

        // ------------------------------------------------------------ presets, recommendation
        // 0..3; VRAM is rounded to 0.1 GB (a "6 GB" card reports 5.98)
        public static int Recommend(double vramGb, int ramGb)
        {
            double v = Math.Round(vramGb, 1);
            if (v < 4 || ramGb < 12) return 0;
            if (v < 6) return 1;
            if (v < 10) return 2;
            return 3;
        }

        public static void ApplyPreset(GfxModel m, int p)
        {
            foreach (GfxRow r in m.Rows)
            {
                if (!r.Preset) continue;
                foreach (string[] d in Defs) if (d[0] == r.Cmd) { r.Cur = d[3 + p]; break; }
                EnsureVal(r);
            }
        }

        // the preset whose values every preset row has now; -1 = own settings
        public static int CurrentPreset(GfxModel m)
        {
            for (int p = 0; p < 4; p++)
            {
                bool all = true;
                foreach (string[] d in Defs)
                {
                    if (d.Length < 4) continue;
                    foreach (GfxRow r in m.Rows) if (r.Cmd == d[0] && !SameVal(r, r.Cur, d[3 + p])) all = false;
                }
                if (all) return p;
            }
            return -1;
        }

        // one step through the list of the row; a missing value starts in the middle
        public static void Step(GfxRow r, int dir)
        {
            if (r.Vals.Count == 0) return;
            int i = IndexOfVal(r, r.Cur);
            if (i < 0) i = r.Vals.Count / 2; else i = Math.Max(0, Math.Min(r.Vals.Count - 1, i + dir));
            r.Cur = r.Vals[i];
        }

        public static int ChangedCount(GfxModel m)
        {
            int n = 0;
            foreach (GfxRow r in m.Rows) if (r.Changed) n++;
            return n;
        }

        public static void Reset(GfxModel m) { foreach (GfxRow r in m.Rows) r.Cur = r.Orig; }

        public static void MarkSaved(GfxModel m)
        {
            foreach (GfxRow r in m.Rows)
            {
                r.Orig = r.Cur;
                if (r.Cur.Length > 0 && (r.InAxr || (r.OptType == "screenmode" && AxrValue(r) != "2"))) { r.InAxr = true; r.AxrVal = AxrValue(r); }
            }
        }

        // "Name: old → new" for every changed row
        public static List<string> Describe(GfxModel m)
        {
            List<string> l = new List<string>();
            foreach (GfxRow r in m.Rows) if (r.Changed) l.Add(r.Name + ": " + r.Label(r.Orig) + " → " + r.Label(r.Cur));
            return l;
        }

        // "" or the yellow note about a resolution that is not the monitor's own
        public static string NonNativeNote(GfxModel m)
        {
            if (m.Hw.Native.Length == 0) return "";
            foreach (GfxRow r in m.Rows)
                if (r.Cmd == "vid_mode" && r.Cur.Length > 0 && !string.Equals(r.Cur, m.Hw.Native, StringComparison.OrdinalIgnoreCase))
                    return "Не родное разрешение монитора (" + m.Hw.Native + ") — картинка растянута";
            return "";
        }

        public static string HwLine1(GfxHw h)
        {
            if (h.Gpu.Length == 0 && h.RamGb == 0 && h.Native.Length == 0) return "Железо: не удалось определить";
            string g = h.Gpu.Length == 0 ? "не удалось определить" : h.Gpu + (h.VramGb >= 0 ? " (" + Math.Round(h.VramGb).ToString("0", Inv) + " ГБ)" : "");
            string mon = h.Native.Length == 0 ? "не удалось определить" : h.Native + (h.Hz > 0 ? " " + h.Hz + " Гц" : "");
            return "Видеокарта: " + g + " · Память: " + (h.RamGb > 0 ? h.RamGb + " ГБ" : "?") + " · Монитор: " + mon;
        }

        public static string HwLine2(GfxHw h) { return "Процессор: " + (h.Cpu.Length == 0 ? "не удалось определить" : h.Cpu); }

        // ------------------------------------------------------------ writing (pure: text in, text out)
        static string FirstWord(string line)
        {
            string t = line.Trim();
            int sp = 0;
            while (sp < t.Length && t[sp] != ' ' && t[sp] != '\t') sp++;
            return t.Substring(0, sp);
        }

        static string UserValue(GfxRow r)
        {
            double d;
            return r.Num && TryNum(Norm(r, r.Cur), out d) ? FmtNum(d) : Norm(r, r.Cur);
        }

        // the menu's own notation of a value: check = true/false, screen mode = 1/2/3, the rest as in user.ltx
        static string AxrValue(GfxRow r)
        {
            string v = UserValue(r);
            if (r.OptType == "check") return v == "on" ? "true" : "false";
            if (r.OptType == "screenmode") return v == "fullscreen" ? "1" : (v == "windowed" ? "3" : "2");
            return v;
        }

        // the axr value of a row in user.ltx notation (true -> on, 1 -> fullscreen)
        public static string AxrAsUser(GfxRow r)
        {
            string v = r.AxrVal.Trim();
            if (r.OptType == "check") return v.ToLowerInvariant() == "true" ? "on" : "off";
            if (r.OptType == "screenmode") return v == "1" ? "fullscreen" : (v == "3" ? "windowed" : "borderless");
            return v;
        }

        // the first line of the command is replaced (its own line ending stays); a missing one goes after the last line that is not a bind
        public static string ApplyUserLtx(string text, GfxModel m)
        {
            string eol = Coop.DomEol(text);
            List<string> lines = new List<string>(), eols = new List<string>();
            Coop.SplitKeep(text, lines, eols);
            foreach (GfxRow r in m.Rows)
            {
                if (!r.Changed || r.Cur.Length == 0) continue;
                string nl = r.Cmd + " " + UserValue(r);
                int hit = -1, lastCmd = -1;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().Length > 0 && !Coop.IsBind(lines[i])) lastCmd = i;
                    if (hit < 0 && string.Equals(FirstWord(lines[i]), r.Cmd, StringComparison.OrdinalIgnoreCase)) hit = i;
                }
                if (hit >= 0) lines[hit] = nl;
                else Coop.InsertLine(lines, eols, lastCmd + 1, nl, eol);
            }
            return Coop.Compose(lines, eols);
        }

        // a new "path = value" line in [options], in alphabetical place, with the spacing of the entries around it
        static bool InsertOption(List<string> lines, List<string> eols, string path, string val, string eol)
        {
            int s = lines.FindIndex(delegate (string l) { string x = Coop.SectionOf(l); return x != null && string.Equals(x, "options", StringComparison.OrdinalIgnoreCase); });
            if (s < 0) return false;
            int at = -1, last = s, eq = -1, ind = 8;
            for (int i = s + 1; i < lines.Count && Coop.SectionOf(lines[i]) == null; i++)
            {
                string k = Coop.KeyOf(lines[i]);
                if (k == null) continue;
                if (eq < 0) { eq = lines[i].IndexOf('='); ind = lines[i].Length - lines[i].TrimStart().Length; }
                last = i;
                if (at < 0 && string.Compare(k, path, StringComparison.OrdinalIgnoreCase) > 0) at = i;
            }
            if (at < 0) at = last + 1;
            string head = new string(' ', ind) + path;
            Coop.InsertLine(lines, eols, at, head + new string(' ', Math.Max(1, eq - head.Length)) + "= " + val, eol);
            return true;
        }

        // the menu's entries follow the final values: every row that has an entry gets the value after "=" fixed when it differs (even if the row did not change);
        // the screen mode (menu default 2) gets its entry when it is missing and not the default. problems = changed rows the menu does not have
        public static string ApplyAxr(string text, GfxModel m, List<string> problems)
        {
            string eol = Coop.DomEol(text);
            List<string> lines = new List<string>(), eols = new List<string>();
            Coop.SplitKeep(text, lines, eols);
            foreach (GfxRow r in m.Rows)
            {
                if (r.Cur.Length == 0) continue;
                if (r.InAxr)
                {
                    if (r.Changed || !SameVal(r, AxrAsUser(r), r.Cur))
                        if (!Keys.SetIniValue(lines, "options", r.OptPath, AxrValue(r)) && problems != null) problems.Add(r.Name);
                }
                else if (r.OptType == "screenmode" && AxrValue(r) != "2") InsertOption(lines, eols, r.OptPath, AxrValue(r), eol);
                else if (r.Changed && problems != null) problems.Add(r.Name);
            }
            return Coop.Compose(lines, eols);
        }

        // ------------------------------------------------------------ reading the machine (never throws)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE dm);

        // the modes of the primary display and its native one (the biggest); hz = refresh rate of the native mode
        static List<string> ReadModes(out string native, out int hz)
        {
            native = ""; hz = 0;
            List<string> res = new List<string>();
            try
            {
                Dictionary<string, int> best = new Dictionary<string, int>();
                List<int[]> all = new List<int[]>();
                for (int i = 0; i < 2000; i++)
                {
                    DEVMODE dm = new DEVMODE();
                    dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                    if (!EnumDisplaySettings(null, i, ref dm)) break;
                    if (dm.dmBitsPerPel < 32 || dm.dmPelsWidth < 800) continue;
                    all.Add(new int[] { dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency });
                }
                all.Sort(delegate (int[] x, int[] y) { int c = (x[0] * x[1]).CompareTo(y[0] * y[1]); return c != 0 ? c : (x[0] != y[0] ? x[0].CompareTo(y[0]) : x[2].CompareTo(y[2])); });
                foreach (int[] a in all)
                {
                    string k = a[0] + "x" + a[1];
                    if (!res.Contains(k)) res.Add(k);
                    best[k] = a[2];
                }
                if (res.Count > 0)
                {
                    native = res[res.Count - 1]; hz = best[native];
                    DEVMODE cur = new DEVMODE();
                    cur.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                    if (EnumDisplaySettings(null, -1, ref cur) && cur.dmPelsWidth + "x" + cur.dmPelsHeight == native && cur.dmDisplayFrequency > 1) hz = cur.dmDisplayFrequency;
                }
            }
            catch (Exception) { }
            return res;
        }

        static double RegVram(object o)
        {
            if (o is long) return (long)o;
            if (o is int) return (int)o;
            byte[] b = o as byte[];
            if (b != null && b.Length >= 8) return BitConverter.ToInt64(b, 0);
            if (b != null && b.Length >= 4) return BitConverter.ToUInt32(b, 0);
            return -1;
        }

        public static GfxHw ReadHw(out List<string> modes)
        {
            GfxHw h = new GfxHw();
            modes = ReadModes(out h.Native, out h.Hz);
            try
            {
                Dictionary<string, double> reg = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    {
                        if (k != null)
                            foreach (string n in k.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey s = k.OpenSubKey(n))
                                    {
                                        if (s == null) continue;
                                        string desc = s.GetValue("DriverDesc") as string;
                                        double v = RegVram(s.GetValue("HardwareInformation.qwMemorySize"));
                                        if (desc != null && v > 0 && (!reg.ContainsKey(desc) || reg[desc] < v)) reg[desc] = v;
                                    }
                                }
                                catch (Exception) { }
                            }
                    }
                }
                catch (Exception) { }
                double bestV = -1;
                string bestN = "";
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController"))
                        foreach (ManagementObject o in s.Get())
                        {
                            string name = Convert.ToString(o["Name"]);
                            if (name.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double v;
                            if (!reg.TryGetValue(name, out v)) { v = o["AdapterRAM"] == null ? -1 : Convert.ToDouble(o["AdapterRAM"]); if (v == 0) v = -1; }
                            if (bestN.Length == 0 || v > bestV) { bestV = v; bestN = name; }
                        }
                }
                catch (Exception) { }
                if (bestN.Length == 0)
                    foreach (KeyValuePair<string, double> kv in reg) if (kv.Value > bestV) { bestV = kv.Value; bestN = kv.Key; }
                h.Gpu = bestN.Trim();
                if (bestV > 0) h.VramGb = bestV / 1073741824.0;
            }
            catch (Exception) { }
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
                    foreach (ManagementObject o in s.Get()) { h.Cpu = Regex.Replace(Convert.ToString(o["Name"]), "\\s+", " ").Trim(); break; }
            }
            catch (Exception) { }
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                    foreach (ManagementObject o in s.Get()) { h.RamGb = (int)Math.Round(Convert.ToDouble(o["TotalPhysicalMemory"]) / 1073741824.0); break; }
            }
            catch (Exception) { }
            return h;
        }

        // ------------------------------------------------------------ reading the real files (read only)
        // reads the game folder (nothing is written)
        public static GfxModel Load(string root, string modlistFile)
        {
            string gamma = Path.Combine(root, "GAMMA"), anomaly = Path.Combine(root, "ANOMALY");
            GfxInput inp = new GfxInput();
            string user = Path.Combine(anomaly, @"appdata\user.ltx");
            if (File.Exists(user)) inp.UserLtx = Keys.ReadLatin(user);
            string af = Coop.FindMcmFile(gamma, anomaly, modlistFile);
            if (af != null) inp.AxrText = Keys.ReadLatin(af);
            foreach (string mod in Keys.EnabledMods(modlistFile))
            {
                string f = Path.Combine(gamma, @"mods\" + mod + @"\gamedata\scripts\ui_options.script");
                if (File.Exists(f)) { try { inp.Script = Keys.ReadLatin(f); break; } catch (Exception) { } }
            }
            if (inp.Script.Length == 0)
            {
                string f = Path.Combine(anomaly, @"gamedata\scripts\ui_options.script");
                if (File.Exists(f)) { try { inp.Script = Keys.ReadLatin(f); } catch (Exception) { } }
            }
            List<string> modes;
            inp.Hw = ReadHw(out modes);
            inp.Modes = modes;
            GfxModel m = Build(inp);
            m.UserPath = user; m.AxrPath = af ?? "";
            return m;
        }

        // sample data for the simulation screens (no files, fixed fake hardware)
        public static GfxModel Demo()
        {
            GfxInput inp = new GfxInput();
            inp.Hw.Gpu = "AMD Radeon RX 6700 XT"; inp.Hw.VramGb = 12; inp.Hw.Cpu = "AMD Ryzen 7 5800X3D 8-Core Processor"; inp.Hw.RamGb = 32; inp.Hw.Native = "2560x1440"; inp.Hw.Hz = 180;
            inp.Modes.AddRange(new string[] { "1280x720", "1600x900", "1920x1080", "2560x1440" });
            inp.UserLtx = "vid_mode 1920x1080\r\nrs_screenmode borderless\r\nrs_v_sync off\r\nr__framelimit 0\r\nfov 95.\r\nrs_vis_distance 1.\r\nr__geometry_lod 1.5\r\ntexture_lod 0\r\nr__tf_aniso 16\r\nr__detail_density 0.8\r\nr__detail_radius 90\r\nr__enable_grass_shadow off\r\nr2_sun_quality st_opt_medium\r\nr2_smaa off\r\n";
            inp.AxrText = "[options]\r\n        video/advanced/detail_density    = 0.8\r\n        video/advanced/v_sync            = false\r\n";
            return Build(inp);
        }
    }
}
