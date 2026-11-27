@echo off
rem Wrapper for run.ps1 (Windows Terminal at 240x65 when available, else the current console).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run.ps1" %*
