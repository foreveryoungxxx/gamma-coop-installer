using System;

namespace GammaCoop
{
    // used instead of Window.cs when installer\webview2 is missing or its DLLs do not load (GC_WV_WHY, set by gamma_coop.ps1): there is no window, the console UI runs
    public partial class App
    {
        bool RunWindow(out int code, out string why)
        {
            code = 0;
            why = Environment.GetEnvironmentVariable("GC_WV_WHY");
            if (string.IsNullOrEmpty(why)) why = "нет файлов WebView2 (папка webview2)";
            return false;
        }

        // the selftest of the window guard: without the window only the second-instance part
        string RunWindowGuardSim() { return "\"a6Window\":\"" + Esc(InstanceGuard.Sim()) + "\""; }
    }
}
