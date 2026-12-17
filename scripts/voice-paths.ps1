. (Join-Path $PSScriptRoot 'common.ps1')
$VoiceHome = if ($env:ZAREK_VOICE_HOME) {
    [IO.Path]::GetFullPath($env:ZAREK_VOICE_HOME)
} else {
    Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio/voice'
}
$VoicePython = Join-Path $VoiceHome '.venv/Scripts/python.exe'
$VoiceModels = Join-Path $VoiceHome 'models'
$VoiceService = Join-Path $ProjectRoot 'services/voice-engine/src/service.py'
$VoiceManifest = Join-Path $ProjectRoot 'models/manifests/voices-v1.json'
