param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
. (Join-Path $PSScriptRoot 'common.ps1')
$exe = Join-Path $ProjectRoot "src/Zarek.Live.Desktop/bin/$Configuration/net10.0-windows/Zarek.Live.Desktop.exe"
if (-not (Test-Path -LiteralPath $exe)) { throw 'Ejecuta scripts/build.ps1 antes de iniciar.' }
Start-Process -FilePath $exe -WorkingDirectory $ProjectRoot
