# Builds StickyReminder.exe and dist\StickyReminderSetup.exe with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$icon = "$PSScriptRoot\installer\app.ico"
if (-not (Test-Path $icon)) { & "$PSScriptRoot\installer\make-icon.ps1" }

& "$fw\csc.exe" /nologo /target:winexe /optimize+ /utf8output `
    "/out:$PSScriptRoot\StickyReminder.exe" "/win32icon:$icon" `
    "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
    "$PSScriptRoot\StickyReminder.cs"
if ($LASTEXITCODE -ne 0) { throw "App build failed" }
Write-Host "Built $PSScriptRoot\StickyReminder.exe"

New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /utf8output `
    "/out:$PSScriptRoot\dist\StickyReminderSetup.exe" "/win32icon:$icon" `
    "/resource:$PSScriptRoot\StickyReminder.exe,app" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll `
    "$PSScriptRoot\installer\Setup.cs"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
Write-Host "Built $PSScriptRoot\dist\StickyReminderSetup.exe"
