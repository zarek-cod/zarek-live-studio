. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    & (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
    $destination = Join-Path $ProjectRoot 'artifacts/builds/0.1.0-preview'
    Invoke-ZarekTool 'dotnet.exe' @('publish', 'src/Zarek.Live.Desktop', '-c', 'Release',
        '-r', 'win-x64', '--self-contained', 'false', '--no-restore', '-o', $destination)
    $connector = Join-Path $destination 'connector'
    $dist = Join-Path $connector 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
    Copy-Item -Path 'services/tiktok-connector/dist/*' -Destination $dist -Force
    Copy-Item -LiteralPath 'services/tiktok-connector/package.json','services/tiktok-connector/package-lock.json' -Destination $connector
    Invoke-ZarekTool 'npm.cmd' @('--prefix', $connector, 'ci', '--omit=dev', '--ignore-scripts')
    Copy-Item -LiteralPath 'docs/user-guide/phase-01-quickstart.md' -Destination (Join-Path $destination 'INSTRUCCIONES.md') -Force
    Get-Item -LiteralPath (Join-Path $destination 'Zarek.Live.Desktop.exe')
} finally {
    Pop-Location
}
