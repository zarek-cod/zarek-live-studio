param([switch]$KokoroOnly, [switch]$HighQuality, [string]$WheelCache)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')
New-Item -ItemType Directory -Path $VoiceHome -Force | Out-Null
if (-not (Test-Path -LiteralPath $VoicePython -PathType Leaf)) {
    $drive = New-Object IO.DriveInfo([IO.Path]::GetPathRoot($VoiceHome))
    if ($drive.AvailableFreeSpace -lt 700MB) { throw 'Se necesitan al menos 700 MiB libres para preparar voz.' }
    Invoke-ZarekTool 'py.exe' @('-3.12', '-m', 'venv', (Join-Path $VoiceHome '.venv'))
}
Invoke-ZarekTool $VoicePython @('-c', "import sys,struct; assert sys.version_info[:2] == (3,12) and struct.calcsize('P') == 8, 'Se requiere CPython 3.12 x64'")
$locked = Join-Path $ProjectRoot 'services/voice-engine/requirements-win-x64-py312.lock'
$piper = Join-Path $ProjectRoot 'services/voice-engine/requirements-piper-win-x64-py312.lock'
$packages = @('-m','pip','--disable-pip-version-check','install','--only-binary=:all:','--require-hashes','-r',$locked)
if (-not $KokoroOnly) { $packages += @('-r',$piper) }
if ($WheelCache) { $packages += @('--no-index','--find-links',(Resolve-Path -LiteralPath $WheelCache).Path) }
Invoke-ZarekTool $VoicePython $packages
Invoke-ZarekTool $VoicePython @('-m','pip','--disable-pip-version-check','check')
& (Join-Path $PSScriptRoot 'install-voice-models.ps1') -KokoroOnly:$KokoroOnly -HighQuality:$HighQuality
Write-Output "Entorno de voz: $VoiceHome"
