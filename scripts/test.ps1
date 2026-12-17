param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')
. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    Invoke-ZarekTool 'npm.cmd' @('--prefix', 'services/tiktok-connector', 'test')
    Invoke-ZarekTool 'dotnet.exe' @('test', 'Zarek.Live.slnx', '-c', $Configuration, '--no-build', '--logger', 'console;verbosity=normal')
} finally {
    Pop-Location
}
