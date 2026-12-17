param([ValidateSet('Debug','Release')][string]$Configuration = 'Release')
. (Join-Path $PSScriptRoot 'voice-paths.ps1')
$oldNetwork = $env:ZAREK_VOICE_NO_NETWORK
$oldTest = $env:ZAREK_VOICE_TEST
$oldPython = $env:PYTHONPATH
Push-Location -LiteralPath $ProjectRoot
try {
    $env:ZAREK_VOICE_NO_NETWORK = '1'
    $env:ZAREK_VOICE_TEST = '1'
    $env:PYTHONPATH = Split-Path -Parent $VoiceService
    Invoke-ZarekTool $VoicePython @('-B','-m','unittest','discover','-s','services/voice-engine/tests','-v')
    Invoke-ZarekTool 'node.exe' @('tests/voice/verify_contract.mjs',$VoicePython,$VoiceService,$VoiceManifest,$VoiceModels)
    & (Join-Path $PSScriptRoot 'test.ps1') -Configuration $Configuration
} finally {
    Pop-Location
    $env:ZAREK_VOICE_NO_NETWORK = $oldNetwork
    $env:ZAREK_VOICE_TEST = $oldTest
    $env:PYTHONPATH = $oldPython
}
