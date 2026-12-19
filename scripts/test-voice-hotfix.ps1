param([ValidateSet('Debug','Release')][string]$Configuration = 'Release')
. (Join-Path $PSScriptRoot 'voice-paths.ps1')

$previousTest = $env:ZAREK_HOTFIX_NEURAL_TEST
$previousGuard = $env:ZAREK_VOICE_NO_NETWORK
$previousEvidence = $env:ZAREK_HOTFIX_AUDIO_REPORT
try {
    $env:ZAREK_HOTFIX_NEURAL_TEST = '1'
    $env:ZAREK_VOICE_NO_NETWORK = '1'
    $env:ZAREK_HOTFIX_AUDIO_REPORT = Join-Path $ProjectRoot 'artifacts/reports/phase-03-hotfix/audio-samples'
    Invoke-ZarekTool $VoicePython @('-B', (Join-Path $ProjectRoot 'tests/voice/capture_hotfix_natural.py'),
        '--service', $VoiceService, '--manifest', $VoiceManifest, '--models', $VoiceModels,
        '--output', $env:ZAREK_HOTFIX_AUDIO_REPORT)
    & (Join-Path $PSScriptRoot 'test-voice.ps1') -Configuration $Configuration
} finally {
    $env:ZAREK_HOTFIX_NEURAL_TEST = $previousTest
    $env:ZAREK_VOICE_NO_NETWORK = $previousGuard
    $env:ZAREK_HOTFIX_AUDIO_REPORT = $previousEvidence
}
