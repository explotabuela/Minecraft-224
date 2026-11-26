@echo off
chcp 65001 >nul
title Minecraft 224
cd /d "%~dp0"
:inicio
echo.
echo === Revisando Geyser y Floodgate ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0actualizar_geyser.ps1"
for /f %%t in ('powershell -NoProfile -Command "[DateTimeOffset]::Now.ToUnixTimeSeconds()"') do set T0=%%t
java -Xmx4G -jar server.jar nogui
for /f %%t in ('powershell -NoProfile -Command "[DateTimeOffset]::Now.ToUnixTimeSeconds()"') do set T1=%%t
set /a DURO=T1-T0
if exist actualizacion.txt if %DURO% LSS 120 (
  echo El server se cerro muy rapido despues de actualizar Geyser. Regresando a la version anterior...
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deshacer_geyser.ps1"
)
if exist actualizacion.txt del actualizacion.txt
echo.
echo El server se apago. Se vuelve a prender en 10 segundos.
echo Para apagarlo de verdad, cierra esta ventana o presiona Ctrl+C.
timeout /t 10
goto inicio
