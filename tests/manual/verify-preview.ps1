param([string]$Executable = 'artifacts/builds/0.1.0-preview/Zarek.Live.Desktop.exe')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$app = Start-Process -FilePath (Resolve-Path -LiteralPath $Executable).Path -PassThru

function Wait-State {
    param([scriptblock]$Check, [string]$Description)
    $limit = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $Check
        if ($value) { return $value }
        Start-Sleep -Milliseconds 80
    } while ($limit.Elapsed.TotalSeconds -lt 8 -and -not $app.HasExited)
    throw "No se pudo verificar $Description"
}

function Find-Control {
    param([string]$Id)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Invoke-Control {
    param([string]$Id)
    $control = Wait-State {
        $candidate = Find-Control $Id
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    } $Id
    $invoke = $control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()
}

try {
    $window = Wait-State {
        $app.Refresh()
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) {
            [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        }
    } 'ventana WPF'
    if ($window.Current.Name -ne 'ZAREK LIVE STUDIO') { throw 'Titulo inesperado' }
    $mode = Find-Control 'ModeText'
    if (-not $mode -or $mode.Current.Name -notlike 'SIMULA*') {
        throw 'La prueba requiere que Simulacion local sea el modo guardado.'
    }
    Invoke-Control 'ConnectButton'
    $child = Wait-State {
        Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id) AND Name='node.exe'"
    } 'proceso Node'
    if ($child.CommandLine -notmatch 'connector[\\/]dist[\\/]index\.js') { throw 'Ruta de conector inesperada' }
    Invoke-Control 'GenerateButton'
    $diagnostic = Wait-State {
        $element = Find-Control 'DiagnosticText'
        if ($element -and $element.Current.Name -match 'recibidos 10') { $element.Current.Name }
    } 'lote de 10 eventos en la interfaz'
    if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(8000) -or $app.ExitCode -ne 0) {
        throw 'La ventana no cerro correctamente'
    }
    if (Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue) { throw 'El proceso Node sigue activo' }
    [pscustomobject]@{ Status = 'PASS'; Window = 'ZAREK LIVE STUDIO'; Events = 10; ChildExited = $true }
} finally {
    if (-not $app.HasExited) { [void]$app.CloseMainWindow() }
    $app.Dispose()
}
