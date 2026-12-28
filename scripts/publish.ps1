. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    & (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
    [xml]$buildProperties = Get-Content -LiteralPath 'Directory.Build.props'
    $destination = Join-Path $ProjectRoot "artifacts/builds/$($buildProperties.Project.PropertyGroup.Version)"
    Invoke-ZarekTool 'dotnet.exe' @('publish', 'src/Zarek.Live.Desktop', '-c', 'Release',
        '-r', 'win-x64', '--self-contained', 'false', '--no-restore', '-o', $destination)
    $connector = Join-Path $destination 'connector'
    $dist = Join-Path $connector 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
    Copy-Item -Path 'services/tiktok-connector/dist/*' -Destination $dist -Force
    Copy-Item -LiteralPath 'services/tiktok-connector/package.json','services/tiktok-connector/package-lock.json' -Destination $connector
    Invoke-ZarekTool 'npm.cmd' @('--prefix', $connector, 'ci', '--omit=dev', '--ignore-scripts')
    $voice = Join-Path $destination 'voice-engine'
    $voiceScripts = Join-Path $destination 'scripts'
    $voiceLocks = Join-Path $destination 'services/voice-engine'
    $voiceModels = Join-Path $destination 'models/manifests'
    New-Item -ItemType Directory -Path $voice,$voiceScripts,$voiceLocks,$voiceModels -Force | Out-Null
    Copy-Item -Path 'services/voice-engine/src/*.py' -Destination $voice -Force
    Copy-Item -Path 'services/voice-engine/*.lock' -Destination $voiceLocks -Force
    Copy-Item -LiteralPath 'models/manifests/voices-v1.json' -Destination $voice
    Copy-Item -LiteralPath 'models/manifests/voices-v1.json','models/manifests/anime-catalog-v1.json' -Destination $voiceModels
    Copy-Item -Path 'models/manifests/*-voices-v1.json' -Destination $voice
    Copy-Item -Path 'models/manifests/*-voices-v1.json' -Destination $voiceModels
    Copy-Item -LiteralPath 'scripts/common.ps1','scripts/voice-paths.ps1','scripts/prepare-voice.ps1',
        'scripts/install-voice-models.ps1','scripts/prepare-voice-cuda.ps1',
        'scripts/prepare-rvc.py','scripts/register-neural-voice-homes.ps1' -Destination $voiceScripts
    Copy-Item -Path 'scripts/prepare-voice-*.ps1' -Destination $voiceScripts -Force
    Copy-Item -LiteralPath 'docs/user-guide/live-comments.md' -Destination (Join-Path $destination 'INSTRUCCIONES.md') -Force
    $guides = @('docs/user-guide/phase-03-hotfix-quickstart.md', 'docs/user-guide/anime-voice-library.md', 'docs/user-guide/importing-voices.md',
        'docs/user-guide/voice-configuration.md')
    Copy-Item -LiteralPath $guides -Destination $destination -Force
    Copy-Item -LiteralPath 'docs/licenses/NAudio-2.4.0.txt' -Destination $destination -Force
    Get-Item -LiteralPath (Join-Path $destination 'Zarek.Live.Desktop.exe')
} finally {
    Pop-Location
}
