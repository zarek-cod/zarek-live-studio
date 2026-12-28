param(
    [string]$ValidationWav,
    [string]$RvcHome,
    [string]$QwenHome,
    [string]$Python312,
    [string]$WheelCache,
    [string]$AssetCache,
    [string]$LocalModel,
    [string]$Samples,
    [ValidateSet('cpu','gpu')][string]$Mode = 'cpu',
    [switch]$WithIndex,
    [switch]$RuntimeOnly
)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')

$localVoice = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio'
if (-not $RvcHome) {
    $RvcHome = if ($env:ZAREK_RVC_HOME) { $env:ZAREK_RVC_HOME } else { Join-Path $localVoice 'voice-rvc' }
}
if (-not $QwenHome) {
    $QwenHome = if ($env:ZAREK_QWEN_HOME) { $env:ZAREK_QWEN_HOME } else { Join-Path $localVoice 'voice-qwen' }
}
$homePath = [IO.Path]::GetFullPath($RvcHome).TrimEnd('\', '/')
$sharedHome = [IO.Path]::GetFullPath($QwenHome).TrimEnd('\', '/')
if ($homePath -in @($VoiceHome.TrimEnd('\', '/'), $sharedHome, (Join-Path $localVoice 'voice-cuda'))) {
    throw 'RVC requiere un directorio de modelos separado.'
}

if (-not $RuntimeOnly) {
    if (-not $ValidationWav) { throw 'Indica -ValidationWav o usa -RuntimeOnly.' }
    $inputWav = (Resolve-Path -LiteralPath $ValidationWav).Path
    if (-not (Test-Path -LiteralPath $inputWav -PathType Leaf)) { throw 'Indica un WAV PCM local.' }
}
$python = Join-Path $homePath '.venv/Scripts/python.exe'
if (-not (Test-Path -LiteralPath $python -PathType Leaf)) {
    $sharedPython = Join-Path $sharedHome '.venv/Scripts/python.exe'
    if (Test-Path -LiteralPath $sharedPython -PathType Leaf) {
        $python = $sharedPython
    } else {
        $runtime = @{ QwenHome = $homePath; RuntimeOnly = $true; Python312 = $Python312; WheelCache = $WheelCache }
        & (Join-Path $PSScriptRoot 'prepare-voice-qwen.ps1') @runtime
    }
}

if ($WithIndex) {
    $locked = Join-Path $ProjectRoot 'services/voice-engine/requirements-rvc-index-win-x64-py312.lock'
    $packages = @('-m','pip','--disable-pip-version-check','install','--no-deps','--require-hashes',
        '--only-binary=:all:','-r',$locked)
    if ($WheelCache) { $packages += @('--no-index','--find-links',(Resolve-Path -LiteralPath $WheelCache).Path) }
    Invoke-ZarekTool $python $packages
}

$preparation = Join-Path $PSScriptRoot 'prepare-rvc.py'
$manifest = Join-Path $ProjectRoot 'models/manifests/rvc-voices-v1.json'
$service = Join-Path $ProjectRoot 'voice-engine/rvc_service.py'
if (-not (Test-Path -LiteralPath $service -PathType Leaf)) {
    $service = Join-Path $ProjectRoot 'services/voice-engine/src/rvc_service.py'
}
if (-not $AssetCache) { $AssetCache = Join-Path $homePath 'cache' }
if (-not $Samples) { $Samples = Join-Path $homePath ('probe/' + [Guid]::NewGuid().ToString('N')) }
$samplePath = [IO.Path]::GetFullPath($Samples)
$bundle = Join-Path $homePath 'bundle'
$options = @('-I', '-B', $preparation, '--cache', [IO.Path]::GetFullPath($AssetCache), '--output', $bundle)
if ($LocalModel) { $options += @('--local-model', (Resolve-Path -LiteralPath $LocalModel).Path) }
if ($WithIndex) { $options += '--with-index' }
if ($RuntimeOnly) { $options += '--shared-only' }
Invoke-ZarekTool $python $options

if ($RuntimeOnly) {
    Write-Output "Runtime RVC preparado en $homePath"
    return
}

New-Item -ItemType Directory -Path $samplePath -Force | Out-Null
$probe = @('-E','-s','-B','-u',$service,'--manifest',$manifest,'--models',$bundle,
    '--output',$samplePath,'--validate-input',$inputWav,'--mode',$Mode)
if ($WithIndex) { $probe += @('--index-rate','0.25') }
Invoke-ZarekTool $python $probe
Write-Output "RVC preparado en $homePath"
Write-Output "Muestra verificada en $samplePath"
