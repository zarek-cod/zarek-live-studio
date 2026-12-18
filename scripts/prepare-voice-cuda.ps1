param(
    [string]$CudaHome = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio/voice-cuda'),
    [string]$WheelCache,
    [string]$Python312,
    [switch]$KokoroOnly
)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')

$cudaRoot = [IO.Path]::GetFullPath($CudaHome).TrimEnd('\', '/')
$baseRoot = [IO.Path]::GetFullPath($VoiceHome).TrimEnd('\', '/')
$defaultRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio/voice'
if ($cudaRoot -eq $defaultRoot) {
    throw 'Elige un directorio CUDA distinto del entorno de voz CPU.'
}
$cudaVenv = Join-Path $cudaRoot '.venv'
$cudaPython = Join-Path $cudaVenv 'Scripts/python.exe'
New-Item -ItemType Directory -Path $cudaRoot -Force | Out-Null
if (-not (Test-Path -LiteralPath $cudaPython -PathType Leaf)) {
    if ($Python312) {
        Invoke-ZarekTool $Python312 @('-m', 'venv', $cudaVenv)
    } else {
        Invoke-ZarekTool 'py.exe' @('-3.12', '-m', 'venv', $cudaVenv)
    }
}
$verifyEnvironment = @'
import importlib.metadata as md
import struct
import sys
assert sys.version_info[:2] == (3, 12) and struct.calcsize('P') == 8, 'Se requiere CPython 3.12 x64'
installed = {item.metadata['Name'].lower() for item in md.distributions()}
assert not installed.intersection({'onnxruntime', 'onnxruntime-directml'}), 'Usa un entorno CUDA independiente'
'@
Invoke-ZarekTool $cudaPython @('-c', $verifyEnvironment)

$locks = Join-Path $ProjectRoot 'services/voice-engine'
$baseLock = Join-Path $cudaRoot 'requirements-base.lock'
Get-Content -LiteralPath (Join-Path $locks 'requirements-win-x64-py312.lock') |
    Where-Object { $_ -notmatch '^onnxruntime==' } |
    Set-Content -LiteralPath $baseLock -Encoding ascii
$pip = @('-m', 'pip', '--disable-pip-version-check', 'install', '--no-cache-dir',
    '--no-deps', '--only-binary=:all:', '--require-hashes', '--index-url', 'https://pypi.org/simple')
$basePackages = $pip + @('-r', $baseLock)
if (-not $KokoroOnly) {
    $basePackages += @('-r', (Join-Path $locks 'requirements-piper-win-x64-py312.lock'))
}
if ($WheelCache) {
    $basePackages += @('--no-index', '--find-links', (Resolve-Path -LiteralPath $WheelCache).Path)
}
Invoke-ZarekTool $cudaPython $basePackages
Invoke-ZarekTool $cudaPython ($pip + @('-r', (Join-Path $locks 'requirements-cuda-probe-win-x64-py312.lock')))

$cudaModels = Join-Path $cudaRoot 'models'
$baseModels = if ($baseRoot -eq $cudaRoot) { Join-Path $defaultRoot 'models' } else { $VoiceModels }
New-Item -ItemType Directory -Path $cudaModels -Force | Out-Null
$index = Get-Content -Raw -Encoding UTF8 -LiteralPath $VoiceManifest | ConvertFrom-Json
foreach ($asset in $index.assets.PSObject.Properties) {
    if ($asset.Name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$') { throw 'Nombre de modelo invalido.' }
    if ($KokoroOnly -and $asset.Name.StartsWith('es_')) { continue }
    $source = Join-Path $baseModels $asset.Name
    $target = Join-Path $cudaModels $asset.Name
    if ((Test-Path -LiteralPath $target) -or -not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    $item = Get-Item -LiteralPath $source
    if (-not $item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -and $item.Length -eq $asset.Value.bytes -and
        (Get-FileHash -LiteralPath $source).Hash -eq $asset.Value.sha256) {
        Copy-Item -LiteralPath $source -Destination $target
    }
}

$previousHome = $env:ZAREK_VOICE_HOME
try {
    $env:ZAREK_VOICE_HOME = $cudaRoot
    & (Join-Path $PSScriptRoot 'install-voice-models.ps1') -KokoroOnly:$KokoroOnly -HighQuality
} finally {
    $env:ZAREK_VOICE_HOME = $previousHome
}
Write-Output "Entorno CUDA preparado en $cudaRoot"
Write-Output 'Para activarlo, define ZAREK_VOICE_HOME con esa ruta y ZAREK_VOICE_CUDA=1 antes de iniciar Zarek.'
