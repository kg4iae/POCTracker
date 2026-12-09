# Installs POC Tracker for the current user, and makes a desktop and Start menu shortcut.
# Run it from PowerShell:  powershell -ExecutionPolicy Bypass -File tools\install.ps1
# Add -NoShortcuts to copy the program only.

param(
    [string]$Source = "",
    [switch]$NoShortcuts
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Source)) { $Source = Join-Path $root "publish" }

$exe = Join-Path $Source "POCTracker.exe"
if (-not (Test-Path $exe)) {
    throw "POCTracker.exe was not found in $Source. Publish the app first."
}

$target = Join-Path $env:LOCALAPPDATA "Programs\POCTracker"
New-Item -ItemType Directory -Force -Path $target | Out-Null

Write-Host "Copying the app to $target ..."
Copy-Item -Path (Join-Path $Source "*") -Destination $target -Recurse -Force

$installedExe = Join-Path $target "POCTracker.exe"

if (-not $NoShortcuts) {
    $shell = New-Object -ComObject WScript.Shell

    $desktop = [Environment]::GetFolderPath("Desktop")
    $link = $shell.CreateShortcut((Join-Path $desktop "POC Tracker.lnk"))
    $link.TargetPath = $installedExe
    $link.WorkingDirectory = $target
    $link.Description = "POC Tracker - HIV and Hepatitis C point of care testing"
    $link.Save()

    $startMenu = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
    $link2 = $shell.CreateShortcut((Join-Path $startMenu "POC Tracker.lnk"))
    $link2.TargetPath = $installedExe
    $link2.WorkingDirectory = $target
    $link2.Description = "POC Tracker"
    $link2.Save()

    Write-Host "Shortcuts made on the desktop and in the Start menu."
}

Write-Host ""
Write-Host "POC Tracker is installed."
Write-Host "App:   $installedExe"
Write-Host "Data:  $env:LOCALAPPDATA\POCTracker"
Write-Host ""
Write-Host "To remove it, delete the folder $target and the two shortcuts."
