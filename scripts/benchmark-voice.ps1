param([ValidateRange(1,10)][int]$Repeats = 3, [ValidateRange(0,1000)][int]$Soak = 100, [switch]$SoakOnly)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')
$benchmark = Join-Path $ProjectRoot 'tests/voice/voice_bench.py'
$evidence = Join-Path $ProjectRoot 'artifacts/reports/phase-02'
$arguments = @('-B',$benchmark,'--service',$VoiceService,'--manifest',$VoiceManifest,
    '--model-dir',$VoiceModels,'--evidence',$evidence,'--repeats',"$Repeats",'--soak',"$Soak")
if ($SoakOnly) {
    if ($Soak -eq 0) { throw 'La prueba de resistencia necesita al menos una solicitud.' }
    $arguments += '--soak-only'
}
Invoke-ZarekTool $VoicePython $arguments
