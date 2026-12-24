@echo off
cd /d "%~dp0.."
set ASPIRE_ALLOW_UNSECURED_TRANSPORT=true
aspire run --project TrainingProject.AppHost
pause
