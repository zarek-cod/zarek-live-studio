param(
    [string]$QwenHome,
    [string]$Python312,
    [string]$WheelCache,
    [Alias('LocalModel')][string]$LocalPackage,
    [string]$Probe = 'all',
    [string]$Samples,
    [switch]$VerifyPackageOnly,
    [switch]$RuntimeOnly
)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')

if (-not $QwenHome) {
    $QwenHome = if ($env:ZAREK_QWEN_HOME) { $env:ZAREK_QWEN_HOME } else {
        Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio/voice-qwen'
    }
}
$homePath = [IO.Path]::GetFullPath($QwenHome).TrimEnd('\', '/')
$localRoot = [Environment]::GetFolderPath('LocalApplicationData')
if ($homePath -in @($VoiceHome.TrimEnd('\', '/'), (Join-Path $localRoot 'Zarek/LiveStudio/voice'),
                  (Join-Path $localRoot 'Zarek/LiveStudio/voice-cuda'))) {
    throw 'Qwen requiere su propio directorio de voz.'
}
$manifest = Join-Path $ProjectRoot 'models/manifests/qwen-voices-v1.json'
$service = Join-Path $ProjectRoot 'voice-engine/qwen_service.py'
if (-not (Test-Path -LiteralPath $service -PathType Leaf)) {
    $service = Join-Path $ProjectRoot 'services/voice-engine/src/qwen_service.py'
}
$requirements = Join-Path $ProjectRoot 'services/voice-engine/requirements-qwen-cu130-win-x64-py312.lock'
$spec = Get-Content -LiteralPath $manifest -Encoding UTF8 -Raw | ConvertFrom-Json
$localModels = if ($LocalPackage) { (Resolve-Path -LiteralPath $LocalPackage).Path }

function Confirm-QwenFile {
    param([string]$Path, [string]$Hash, [long]$Bytes = 0)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $file = Get-Item -LiteralPath $Path
    if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Se esperaba un archivo local regular.' }
    return (($Bytes -eq 0 -or $file.Length -eq $Bytes) -and (Get-FileHash -LiteralPath $Path).Hash -eq $Hash)
}

function Confirm-QwenAssetName([string]$Name) {
    if ($Name -notmatch '^(?:speech_tokenizer/)?[a-zA-Z0-9][a-zA-Z0-9_.-]*$') {
        throw 'Nombre de archivo de voz inválido.'
    }
}

if ($VerifyPackageOnly) {
    if (-not $localModels) { throw 'Indica la ruta local del paquete con -LocalPackage.' }
    foreach ($item in $spec.assets.PSObject.Properties) {
        Confirm-QwenAssetName $item.Name
        if (-not (Confirm-QwenFile (Join-Path $localModels $item.Name) $item.Value.sha256 $item.Value.bytes)) {
            throw "Archivo de importación inválido: $($item.Name)"
        }
    }
    Write-Output "Paquete Qwen verificado: $($spec.model) @ $($spec.revision)"
    return
}

New-Item -ItemType Directory -Path $homePath -Force | Out-Null

$venv = Join-Path $homePath '.venv'
$python = Join-Path $venv 'Scripts/python.exe'
if (-not (Test-Path -LiteralPath $python -PathType Leaf)) {
    if ($Python312) {
        Invoke-ZarekTool $Python312 @('-m', 'venv', $venv)
    } else {
        Invoke-ZarekTool 'py.exe' @('-3.12', '-m', 'venv', $venv)
    }
}
Invoke-ZarekTool $python @('-c', "import struct,sys; assert sys.version_info[:2] == (3,12) and struct.calcsize('P') == 8, 'Se requiere CPython 3.12 x64'")

$wheelPath = if ($WheelCache) { (Resolve-Path -LiteralPath $WheelCache).Path } else { Join-Path $homePath 'wheels' }
New-Item -ItemType Directory -Path $wheelPath -Force | Out-Null
$libraries = @(
    @{
        name = 'torch-2.14.0+cu130-cp312-cp312-win_amd64.whl'
        url = 'https://download-r2.pytorch.org/whl/cu130/torch-2.14.0%2Bcu130-cp312-cp312-win_amd64.whl'
        sha256 = '6a20371bf5af2af933a6149e5ec13f7ea7ad506276137dae9386f98d236c02ff'
        bytes = 1990604486
    }
    @{
        name = 'torchaudio-2.11.0+cu130-cp312-cp312-win_amd64.whl'
        url = 'https://download-r2.pytorch.org/whl/cu130/torchaudio-2.11.0%2Bcu130-cp312-cp312-win_amd64.whl'
        sha256 = 'f74949f9ace1e4a6cf9468bdb3211b9cfa0af6ea348125471ac71c8621d6c77d'
        bytes = 1722734
    }
)

function Install-QwenFile {
    param([string]$Target, [string]$Source, [string]$Hash, [long]$Bytes = 0, [string]$LocalCopy)
    if ($LocalCopy) {
        if (-not (Confirm-QwenFile $LocalCopy $Hash $Bytes)) {
            throw "Archivo de importación inválido: $([IO.Path]::GetFileName($Target))"
        }
        if ([IO.Path]::GetFullPath($LocalCopy) -eq [IO.Path]::GetFullPath($Target)) { return }
    }
    if (Confirm-QwenFile $Target $Hash $Bytes) { return }
    $parent = Split-Path -Parent $Target
    New-Item -Path $parent -ItemType Directory -Force | Out-Null
    $staging = "$Target.download"
    if ($LocalCopy) {
        Copy-Item -LiteralPath $LocalCopy -Destination $staging -Force
    } elseif (-not (Confirm-QwenFile $staging $Hash $Bytes)) {
        Invoke-ZarekTool 'curl.exe' @('--proto','=https','--proto-redir','=https','--fail','--location','--silent',
            '--show-error','--retry','2','--max-time','1800','--max-filesize',"$Bytes",'--output',$staging,$Source)
    }
    if (-not (Confirm-QwenFile $staging $Hash $Bytes)) { throw "SHA-256 incorrecto: $([IO.Path]::GetFileName($Target))" }
    Move-Item -LiteralPath $staging -Destination $Target -Force
}

foreach ($library in $libraries) {
    Install-QwenFile (Join-Path $wheelPath $library.name) $library.url $library.sha256 $library.bytes
}
Invoke-ZarekTool $python @('-m','pip','--disable-pip-version-check','install','--no-cache-dir','--no-deps',
    '--require-hashes','--only-binary=:all:','--index-url','https://pypi.org/simple','--find-links',$wheelPath,'-r',$requirements)
if ($RuntimeOnly) {
    Write-Output "Entorno neuronal preparado en $homePath"
    return
}
Invoke-ZarekTool $python @('-c', "import torch; assert torch.cuda.is_available() and torch.cuda.is_bf16_supported(), 'Qwen VoiceDesign requiere CUDA con BF16'; x=torch.ones((2,2),device='cuda',dtype=torch.bfloat16); assert (x@x)[0,0].item()==2")

if (-not $Samples) { $Samples = Join-Path $homePath ('probe/' + [Guid]::NewGuid().ToString('N')) }
$samplePath = [IO.Path]::GetFullPath($Samples)
New-Item -ItemType Directory -Path $samplePath -Force | Out-Null
$models = Join-Path $homePath 'models'
New-Item -ItemType Directory -Path $models -Force | Out-Null
foreach ($item in $spec.assets.PSObject.Properties) {
    $name = $item.Name
    Confirm-QwenAssetName $name
    $existing = if ($localModels) { Join-Path $localModels $name }
    $source = "https://huggingface.co/$($spec.model)/resolve/$($spec.revision)/$name"
    Install-QwenFile (Join-Path $models $name) $source $item.Value.sha256 $item.Value.bytes $existing
}
Invoke-ZarekTool $python @('-E','-s','-B','-u',$service,'--manifest',$manifest,'--models',$models,
    '--output',$samplePath,'--probe',$Probe,'--report',(Join-Path $samplePath 'qwen-validation.json'))
Write-Output "Qwen preparado en $homePath"
Write-Output "Muestras verificadas en $samplePath"
