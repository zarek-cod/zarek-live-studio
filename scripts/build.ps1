param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    Invoke-ZarekTool 'npm.cmd' @('--prefix', 'services/tiktok-connector', 'run', 'build')
    Copy-Item -LiteralPath 'contracts/ipc-v1.schema.json' -Destination 'services/tiktok-connector/dist'
    Invoke-ZarekTool 'dotnet.exe' @('build', 'Zarek.Live.slnx', '-c', $Configuration, '--no-restore')
} finally {
    Pop-Location
}
