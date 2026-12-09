using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Threading;

namespace GammaCoop
{
    // what the hub knows about Radmin VPN (the friends play over its 26.x.x.x network)
    class RadminInfo
    {
        public string State = "none";      // on = service runs | off = installed, not running | none = not installed
        public string Ip = "";
        public bool Gui;                   // the Radmin VPN window process runs
        public string GuiPath = "";        // RvRvpnGui.exe, if found
    }

    static class Radmin
    {
        const string Service = "RvControlSvc";
        static string cachedDir;           // install folder from the registry (found rarely, the scan is slow)
        static DateTime regScan = DateTime.MinValue;

        static string GuiInDirs(string extra)
        {
            List<string> dirs = new List<string>();
            if (!string.IsNullOrEmpty(extra)) dirs.Add(extra);
            dirs.Add(Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "", "Radmin VPN"));
            dirs.Add(Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? "", "Radmin VPN"));
            foreach (string d in dirs)
            {
                try { string f = Path.Combine(d, "RvRvpnGui.exe"); if (d.Length > 0 && File.Exists(f)) return f; }
                catch (Exception) { }
            }
            return "";
        }

        static string RegistryDir()
        {
            if ((DateTime.UtcNow - regScan).TotalSeconds < 60) return cachedDir;
            regScan = DateTime.UtcNow;
            cachedDir = null;
            foreach (Microsoft.Win32.RegistryView view in new Microsoft.Win32.RegistryView[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                try
                {
                    using (Microsoft.Win32.RegistryKey bk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view))
                    using (Microsoft.Win32.RegistryKey un = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (un == null) continue;
                        foreach (string name in un.GetSubKeyNames())
                        {
                            using (Microsoft.Win32.RegistryKey k = un.OpenSubKey(name))
                            {
                                string dn = k == null ? null : k.GetValue("DisplayName") as string;
                                if (dn == null || !dn.StartsWith("Radmin VPN", StringComparison.OrdinalIgnoreCase)) continue;
                                string loc = k.GetValue("InstallLocation") as string;
                                cachedDir = string.IsNullOrEmpty(loc) ? "" : loc;
                                return cachedDir;
                            }
                        }
                    }
                }
                catch (Exception) { }
            }
            return cachedDir;
        }

        static string FindIp()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if ((ni.Description ?? "").IndexOf("Radmin", StringComparison.OrdinalIgnoreCase) < 0 && (ni.Name ?? "").IndexOf("Radmin", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) return ua.Address.ToString();
                }
            }
            catch (Exception) { }
            return "";
        }

        // slow (services, registry, adapters): call from a background thread
        public static RadminInfo Probe()
        {
            RadminInfo r = new RadminInfo();
            bool svc = false, running = false;
            try
            {
                using (ServiceController sc = new ServiceController(Service))
                {
                    running = sc.Status == ServiceControllerStatus.Running;
                    svc = true;
                }
            }
            catch (Exception) { }
            r.GuiPath = GuiInDirs(null);
            bool installed = svc || r.GuiPath.Length > 0;
            if (!installed)
            {
                string d = RegistryDir();
                if (d != null) { installed = true; r.GuiPath = GuiInDirs(d); }
            }
            if (!installed) return r;
            r.State = running ? "on" : "off";
            try { r.Gui = Process.GetProcessesByName("RvRvpnGui").Length > 0; } catch (Exception) { }
            if (running) r.Ip = FindIp();
            return r;
        }

        // we run as admin: start the service and wait for it
        public static bool StartService(int seconds)
        {
            try
            {
                using (ServiceController sc = new ServiceController(Service))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(seconds));
                    }
                    return sc.Status == ServiceControllerStatus.Running;
                }
            }
            catch (Exception) { return false; }
        }
    }

    public partial class App
    {
        volatile RadminInfo radmin;        // last probe (null = none yet)
        bool radminWatch;
        readonly List<string> simRadminActions = new List<string>();
        static readonly RadminInfo SimRadmin = new RadminInfo { State = "on", Ip = "26.10.20.30", Gui = true };

        RadminInfo RadminNow() { return simulate ? SimRadmin : radmin; }

        // every 4 s in the background; the first result comes at once
        void StartRadminWatch()
        {
            if (simulate || radminWatch) return;
            radminWatch = true;
            Thread th = new Thread(delegate ()
            {
                while (true)
                {
                    try { radmin = Radmin.Probe(); }
                    catch (Exception e) { Log("Radmin VPN: " + e.Message); }
                    Thread.Sleep(4000);
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        // one line of the console hub (null = nothing known yet)
        string RadminLine()
        {
            RadminInfo r = RadminNow();
            if (r == null) return null;
            if (r.State == "on") return "Radmin VPN: запущен" + (r.Ip.Length > 0 ? " · " + r.Ip : "") + (r.Gui ? "" : "   [W] открыть окно");
            if (r.State == "off") return "Radmin VPN: не запущен — [W] запустить";
            return "Radmin VPN: не установлен — [W] скачать";
        }

        Dictionary<string, object> RadminSnap()
        {
            RadminInfo r = RadminNow();
            return r == null ? null : Dict("state", r.State, "ip", r.Ip, "gui", r.Gui);
        }

        // [W]: install -> start -> open the window
        void RadminKey()
        {
            RadminInfo r = RadminNow();
            if (r == null) { SetMsg("Ещё смотрю, есть ли Radmin VPN — нажми [W] ещё раз", CMuted, 3); return; }
            if (simulate) { simRadminActions.Add(r.State + (r.State == "on" && !r.Gui ? "/gui" : "")); Log("Radmin VPN [W] (симуляция): " + r.State); return; }
            if (r.State == "none")
            {
                OpenForUser("https://www.radmin-vpn.com/ru/");
                SetMsg("Открываю сайт Radmin VPN — скачай и поставь, потом нажми [W] ещё раз", COk, 6);
            }
            else if (r.State == "off")
            {
                SetMsg("Запускаю Radmin VPN…", CMuted, 12);
                Thread th = new Thread(delegate ()
                {
                    bool ok = Radmin.StartService(10);
                    RadminInfo n = null;
                    try { n = Radmin.Probe(); radmin = n; } catch (Exception) { }
                    string gp = n != null && n.GuiPath.Length > 0 ? n.GuiPath : r.GuiPath;
                    if (ok && gp.Length > 0) OpenForUser(gp);
                    Log("Radmin VPN: служба " + (ok ? "запущена" : "не запустилась") + (gp.Length > 0 ? ", окно " + gp : ", окно не найдено"));
                    if (ok) SetMsg("Radmin VPN запущен — войди в свою сеть в его окне", COk, 6);
                    else SetMsg("Radmin VPN не запустился — открой его ярлыком вручную", CWarn, 8);
                });
                th.IsBackground = true;
                th.Start();
            }
            else if (!r.Gui)
            {
                if (r.GuiPath.Length > 0) { OpenForUser(r.GuiPath); SetMsg("Открываю окно Radmin VPN", COk, 4); }
                else SetMsg("Radmin VPN запущен, но окно не нашёл — открой его ярлыком", CWarn, 6);
            }
            else SetMsg("Radmin VPN уже запущен" + (r.Ip.Length > 0 ? " · IP " + r.Ip : ""), COk, 4);
        }
    }
}
