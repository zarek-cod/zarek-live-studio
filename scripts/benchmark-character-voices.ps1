param([switch]$SkipNatural, [ValidateRange(1,10)][int]$Repeats = 3)

. (Join-Path $PSScriptRoot 'voice-paths.ps1')
$evidence = Join-Path $ProjectRoot 'artifacts/reports/phase-03'
$previousGuard = $env:ZAREK_VOICE_NO_NETWORK
$previousTest = $env:ZAREK_VOICE_TEST
$previousEvidence = $env:ZAREK_CHARACTER_REPORT_DIR
Push-Location -LiteralPath $ProjectRoot
try {
    $env:ZAREK_VOICE_NO_NETWORK = '1'
    $env:ZAREK_VOICE_TEST = '1'
    $env:ZAREK_CHARACTER_REPORT_DIR = Join-Path $evidence 'originales'
    Invoke-ZarekTool 'dotnet.exe' @('test', 'tests/Zarek.Live.Tests.csproj', '-c', 'Release', '--no-build',
        '--filter', 'FullyQualifiedName~RealOfflineOriginalsGeneratePcmAndSwitchProfiles')
    if (-not $SkipNatural) {
        $benchmark = Join-Path $ProjectRoot 'tests/voice/voice_bench.py'
        $natural = Join-Path $evidence 'naturales'
        Invoke-ZarekTool $VoicePython @('-B', $benchmark, '--service', $VoiceService, '--manifest', $VoiceManifest,
            '--model-dir', $VoiceModels, '--evidence', $natural, '--repeats', "$Repeats", '--soak', '0')
    }
} finally {
    Pop-Location
    $env:ZAREK_VOICE_NO_NETWORK = $previousGuard
    $env:ZAREK_VOICE_TEST = $previousTest
    $env:ZAREK_CHARACTER_REPORT_DIR = $previousEvidence
}
