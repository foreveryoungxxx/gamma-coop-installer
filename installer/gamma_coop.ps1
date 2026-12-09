param(
    [switch]$Headless,
    [int]$Frames = 0,
    [switch]$Simulate,
    [switch]$Console,
    [string]$Move = ''
)

$root = $PSScriptRoot
$code = 0
try {
    $files = 'Tui.cs', 'Engine.cs', 'Coop.cs', 'CoopBase.cs', 'Keys.cs', 'Graphics.cs', 'InstallUi.cs', 'Safety.cs', 'Progress.cs', 'Finder.cs', 'Hub.cs', 'View.cs', 'Integrity.cs', 'FastZip.cs', 'UpdateGuard.cs', 'SimTests.cs', 'Media.cs', 'Characters.cs', 'Radmin.cs', 'Settings.cs', 'Mover.cs', 'AddMod.cs', 'TeamUi.cs', 'UpdateUi.cs', 'launcher\CrashLogs.cs', 'launcher\SyncCheck.cs', 'SelfUpdate.cs'
    $refs = 'System.Core', 'System.Management', 'System.Web.Extensions', 'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Windows.Forms', 'System.Drawing', 'System.ServiceProcess'
    # the window needs the WebView2 DLLs (installer\webview2); without them a stub is compiled and the console UI runs
    $wv = Join-Path $root 'webview2'
    $wvCore = Join-Path $wv 'Microsoft.Web.WebView2.Core.dll'
    $wvForms = Join-Path $wv 'Microsoft.Web.WebView2.WinForms.dll'
    if ((Test-Path $wvCore) -and (Test-Path $wvForms)) {
        # files of a zip downloaded from the internet carry a "from the internet" mark and .NET refuses to load such DLLs
        Get-ChildItem -Path $wv -File | Unblock-File -ErrorAction SilentlyContinue
        try {
            Add-Type -Path $wvCore
            Add-Type -Path $wvForms
            $files += 'Window.cs'
            $refs += $wvCore, $wvForms
        }
        catch {
            # no window then: the console UI runs and its log says why
            $env:GC_WV_WHY = 'WebView2 не загрузился: ' + $_.Exception.Message
            $files += 'WindowStub.cs'
        }
    }
    else { $files += 'WindowStub.cs' }
    $src = $files | ForEach-Object { Join-Path $root $_ }
    Add-Type -Path $src -ReferencedAssemblies $refs
    # a move handed over by the window that started it: the journal to continue (read by the App through GC_MOVE)
    if ($Move) { $env:GC_MOVE = $Move }
    $code = [GammaCoop.App]::Run($root, [bool]$Headless, $Frames, [bool]$Simulate, (-not $Console))
}
catch {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $logs = Join-Path $root 'logs'
    if (-not (Test-Path $logs)) { New-Item -ItemType Directory -Path $logs | Out-Null }
    $logFile = Join-Path $logs "gamma_coop_$stamp.log"
    $text = ($_ | Out-String) + "`r`n" + $_.ScriptStackTrace
    [System.IO.File]::AppendAllText($logFile, "$(Get-Date -Format 'HH:mm:ss.fff')  ОШИБКА: $text`r`n", (New-Object System.Text.UTF8Encoding($true)))
    Write-Host ''
    Write-Host 'Ой, установщик упал с ошибкой:' -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Yellow
    Write-Host "Подробности записаны в файл: $logFile"
    $code = 1
    if (-not $Headless) {
        # the console may be hidden (window mode): say it in a message box too
        try {
            Add-Type -AssemblyName System.Windows.Forms
            [void][System.Windows.Forms.MessageBox]::Show("Установщик упал с ошибкой:`n$($_.Exception.Message)`n`nПодробности в файле:`n$logFile", 'G.A.M.M.A. Coop', 'OK', 'Error')
        } catch { }
        if ($Console) {
            Write-Host 'Нажми любую клавишу, чтобы закрыть окно...'
            try { $null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown') } catch { Start-Sleep -Seconds 10 }
        }
    }
}
exit $code
