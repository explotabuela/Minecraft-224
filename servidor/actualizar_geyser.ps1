# Minecraft 224: antes de prender el server revisa si hay Geyser o Floodgate nuevos para Java 26.3.
# Solo baja de Modrinth (oficial), revisa que el archivo venga completo y guarda el viejo en mods_respaldo.
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$version = '26.3'
$mods = Join-Path $PSScriptRoot 'mods'
$respaldo = Join-Path $PSScriptRoot 'mods_respaldo'
$registro = Join-Path $PSScriptRoot 'actualizacion.txt'
$agente = 'explotabuela/minecraft-224'
if (Test-Path $registro) { Remove-Item $registro }

foreach ($p in @(@{ slug = 'geyser'; patron = 'Geyser-Fabric*.jar' }, @{ slug = 'floodgate'; patron = 'Floodgate-Fabric*.jar' })) {
    try {
        $url = "https://api.modrinth.com/v2/project/$($p.slug)/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%22$version%22%5D"
        $lista = Invoke-RestMethod -Uri $url -UserAgent $agente -TimeoutSec 20
        if (-not $lista -or $lista.Count -eq 0) { Write-Host "[$($p.slug)] no hay version para $version, se queda el que esta"; continue }
        $v = $lista[0]
        $f = $v.files | Where-Object { $_.primary } | Select-Object -First 1
        if (-not $f) { $f = $v.files[0] }
        $esperado = $f.hashes.sha512.ToLower()
        $actual = Get-ChildItem -Path $mods -Filter $p.patron | Select-Object -First 1
        if ($actual -and (Get-FileHash $actual.FullName -Algorithm SHA512).Hash.ToLower() -eq $esperado) {
            Write-Host "[$($p.slug)] ya esta al dia ($($v.version_number))"; continue
        }
        $tmp = Join-Path $env:TEMP $f.filename
        Invoke-WebRequest -Uri $f.url -OutFile $tmp -UserAgent $agente -TimeoutSec 120
        if ((Get-FileHash $tmp -Algorithm SHA512).Hash.ToLower() -ne $esperado) {
            Remove-Item $tmp; throw "el archivo bajado no coincide con el oficial, no lo uso"
        }
        New-Item -ItemType Directory -Force -Path $respaldo | Out-Null
        $viejo = ''
        if ($actual) { Move-Item $actual.FullName (Join-Path $respaldo $actual.Name) -Force; $viejo = $actual.Name }
        Move-Item $tmp (Join-Path $mods $f.filename) -Force
        Add-Content $registro "$viejo|$($f.filename)"
        Write-Host "[$($p.slug)] actualizado a $($v.version_number)"
    }
    catch { Write-Host "[$($p.slug)] no se pudo revisar ($($_.Exception.Message)). Se queda el que esta." }
}
