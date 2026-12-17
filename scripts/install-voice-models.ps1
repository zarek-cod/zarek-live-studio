param([switch]$KokoroOnly, [switch]$HighQuality)
. (Join-Path $PSScriptRoot 'voice-paths.ps1')
New-Item -ItemType Directory -Path $VoiceModels -Force | Out-Null
$index = Get-Content -Raw -Encoding UTF8 -LiteralPath $VoiceManifest | ConvertFrom-Json
foreach ($asset in $index.assets.PSObject.Properties) {
    if ($asset.Name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$') { throw 'Nombre de modelo invalido.' }
    if ($KokoroOnly -and $asset.Name.StartsWith('es_')) { continue }
    if ($asset.Value.optional -and -not $HighQuality) { continue }
    $target = Join-Path $VoiceModels $asset.Name
    if (Test-Path -LiteralPath $target) {
        $item = Get-Item -LiteralPath $target
        if ($item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Modelo enlazado.' }
        if ($item.Length -eq $asset.Value.bytes -and (Get-FileHash -LiteralPath $target).Hash -eq $asset.Value.sha256) {
            Write-Output "Verificado $($asset.Name)"
            continue
        }
    }
    $drive = New-Object IO.DriveInfo([IO.Path]::GetPathRoot($VoiceModels))
    if ($drive.AvailableFreeSpace -lt ($asset.Value.bytes + 16MB)) { throw 'Espacio insuficiente para el modelo.' }
    $temporary = Join-Path $VoiceModels ([Guid]::NewGuid().ToString('N') + '.download')
    try {
        Invoke-ZarekTool 'curl.exe' @('--proto', '=https', '--proto-redir', '=https', '--fail', '--location',
            '--silent', '--show-error', '--retry', '2', '--max-time', '240', '--max-filesize',
            "$($asset.Value.bytes)", '--output', $temporary, $asset.Value.url)
        if ((Get-Item -LiteralPath $temporary).Length -ne $asset.Value.bytes -or
            (Get-FileHash -LiteralPath $temporary).Hash -ne $asset.Value.sha256) {
            throw "La descarga de $($asset.Name) no coincide con el manifiesto."
        }
        Move-Item -LiteralPath $temporary -Destination $target -Force
        Write-Output "Instalado $($asset.Name) ($($asset.Value.bytes) bytes)"
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    }
}
