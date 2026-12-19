param([string]$QwenHome, [string]$RvcHome)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $QwenHome -and -not $RvcHome) {
    throw 'Indica al menos el directorio de Qwen o el de RVC.'
}
$settingsRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Zarek/LiveStudio'
New-Item -ItemType Directory -Path $settingsRoot -Force | Out-Null
$file = Join-Path $settingsRoot 'neural-voice-homes.json'
$configuration = [ordered]@{ version = 1 }
if (Test-Path -LiteralPath $file) {
    $stored = Get-Item -LiteralPath $file
    if ($stored.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $stored.Length -gt 4096) {
        throw 'Configuración local de voces inválida.'
    }
    $previous = Get-Content -Raw -Encoding UTF8 -LiteralPath $file | ConvertFrom-Json
    if ($previous.version -ne 1) { throw 'Versión de configuración local desconocida.' }
    foreach ($key in 'qwen','rvc') {
        if ($previous.$key) { $configuration[$key] = [string]$previous.$key }
    }
}

if ($QwenHome) {
    $candidate = (Resolve-Path -LiteralPath $QwenHome).Path
    if (-not (Test-Path -LiteralPath (Join-Path $candidate 'models/qwen-validated-v1.json') -PathType Leaf)) {
        throw 'Qwen debe completar su prueba local antes de registrar el entorno.'
    }
    $configuration['qwen'] = $candidate
}
if ($RvcHome) {
    $candidate = (Resolve-Path -LiteralPath $RvcHome).Path
    if (-not ((Test-Path -LiteralPath (Join-Path $candidate 'bundle/verified-voices.json') -PathType Leaf) -or
        (Test-Path -LiteralPath (Join-Path $candidate 'models/verified-voices.json') -PathType Leaf))) {
        throw 'RVC debe completar su prueba local antes de registrar el entorno.'
    }
    $configuration['rvc'] = $candidate
}
$temp = Join-Path $settingsRoot ([Guid]::NewGuid().ToString('N') + '.part')
try {
    [IO.File]::WriteAllText($temp, ($configuration | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $temp -Destination $file -Force
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
Write-Output 'Entornos verificados registrados. Abre Zarek de nuevo para ver las voces.'
