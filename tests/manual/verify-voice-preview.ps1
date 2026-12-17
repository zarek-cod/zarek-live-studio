param([string]$Executable = 'artifacts/builds/0.2.0-preview/Zarek.Live.Desktop.exe')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$guard = $env:ZAREK_VOICE_NO_NETWORK
$env:ZAREK_VOICE_NO_NETWORK = '1'
try { $app = Start-Process -FilePath (Resolve-Path -LiteralPath $Executable).Path -PassThru }
finally { $env:ZAREK_VOICE_NO_NETWORK = $guard }

function Wait-Voice {
    param([scriptblock]$Check,[string]$Stage)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 25 -and -not $app.HasExited) {
        $result = & $Check
        if ($result) { return $result }
        Start-Sleep -Milliseconds 80
    }
    throw "No se pudo verificar $Stage"
}

function Find-Voice {
    param([string]$Id)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

try {
    $window = Wait-Voice {
        $app.Refresh()
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) {
            [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        }
    } 'ventana'
    $title = $window.Current.Name
    if ($title -ne 'ZAREK LIVE STUDIO') { throw 'Titulo de ventana inesperado.' }
    $tab = Wait-Voice { Find-Voice 'VoiceTab' } 'pestana de voz'
    $tab.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $play = Wait-Voice {
        $button = Find-Voice 'VoiceGenerate'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'catalogo de voz'
    $process = Wait-Voice {
        Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id) AND Name='python.exe'"
    } 'proceso Python'
    if ($process.CommandLine -notmatch 'voice-engine[\\/]service\.py') { throw 'Servicio publicado inesperado' }
    $play.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $detail = Wait-Voice {
        $element = Find-Voice 'VoiceDetail'
        if ($element -and $element.Current.Name -match 'audio \d') { $element.Current.Name }
    } 'sintesis y reproduccion'
    if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(10000) -or $app.ExitCode -ne 0) {
        throw 'Cierre de la aplicacion incompleto'
    }
    if (Get-Process -Id $process.ProcessId -ErrorAction SilentlyContinue) { throw 'El proceso Python sigue activo' }
    [pscustomobject]@{ Status = 'PASS'; Window = $title; OfflineGuard = $true; Detail = $detail; VoiceChildExited = $true }
} finally {
    if (-not $app.HasExited) { [void]$app.CloseMainWindow() }
    $app.Dispose()
}
