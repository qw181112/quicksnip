param(
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
$taskName = "QuickSnip_Admin"
$exePath = Join-Path $PSScriptRoot "QuickSnip.exe"

# Ensure running as Administrator; if not, re-launch elevated
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($Uninstall) { $argList += " -Uninstall" }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argList
    exit 0
}

if ($Uninstall) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed scheduled task: $taskName"
    Start-Sleep -Seconds 2
    exit 0
}

if (-not (Test-Path $exePath)) {
    Write-Host "ERROR: QuickSnip.exe not found at $exePath"
    Read-Host "Press Enter to exit"
    exit 1
}

# Remove normal non-admin startup registry entry if present
Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "QuickSnip" -ErrorAction SilentlyContinue

# Stop currently running non-admin QuickSnip.exe
Get-Process -Name "QuickSnip" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 600

$action = New-ScheduledTaskAction -Execute $exePath -WorkingDirectory $PSScriptRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $taskName `
    -Action $action `
    -Trigger $trigger `
    -Principal $principal `
    -Settings $settings `
    -Description "Launch QuickSnip with Administrator privileges at logon without UAC prompt" `
    -Force | Out-Null

# Start immediately with Admin privileges
Start-ScheduledTask -TaskName $taskName

Write-Host "Success! QuickSnip is now running as Administrator and will auto-start at login without UAC."
Start-Sleep -Seconds 2
