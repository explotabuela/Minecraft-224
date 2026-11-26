# Regresa Geyser/Floodgate a la version de antes (si el server no prendio despues de actualizar)
$mods = Join-Path $PSScriptRoot 'mods'
$respaldo = Join-Path $PSScriptRoot 'mods_respaldo'
$registro = Join-Path $PSScriptRoot 'actualizacion.txt'
if (-not (Test-Path $registro)) { exit }
foreach ($linea in Get-Content $registro) {
    $viejo, $nuevo = $linea.Split('|')
    if ($nuevo -and (Test-Path (Join-Path $mods $nuevo))) { Remove-Item (Join-Path $mods $nuevo) -Force }
    if ($viejo -and (Test-Path (Join-Path $respaldo $viejo))) { Move-Item (Join-Path $respaldo $viejo) (Join-Path $mods $viejo) -Force }
    Write-Host "Regresado: $viejo"
}
Remove-Item $registro
