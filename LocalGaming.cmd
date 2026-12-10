@echo off
rem LocalGaming: prepara este PC (pergunta antes de instalar qualquer coisa) e inicia o servidor.
rem Parametros opcionais: -Rebuild (recompilar), -Yes (aceitar tudo), -NoStart (so preparar).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\localgaming.ps1" %*
if errorlevel 1 pause
