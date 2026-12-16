@echo off
:: LaunchPad kiadas - dupla kattintassal indithato
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" %*
