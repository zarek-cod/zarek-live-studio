. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    Invoke-ZarekTool 'node.exe' @('-e', "if (process.platform !== 'win32' || process.arch !== 'x64' || !process.version.startsWith('v26.')) process.exit(1)")
    Invoke-ZarekTool 'npm.cmd' @('--prefix', 'services/tiktok-connector', 'ci', '--ignore-scripts')
    Invoke-ZarekTool 'dotnet.exe' @('restore', 'Zarek.Live.slnx', '--locked-mode')
} finally {
    Pop-Location
}
