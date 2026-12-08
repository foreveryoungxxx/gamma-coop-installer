using System;

namespace GammaCoop
{
    // used instead of Window.cs when installer\webview2 is missing: there is no window, the console UI runs
    public partial class App
    {
        bool RunWindow(out int code, out string why)
        {
            code = 0;
            why = "нет файлов WebView2 (папка webview2)";
            return false;
        }
    }
}
