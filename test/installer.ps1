# Installs and uninstalls into a sandbox (/testroot), so the real system is not touched.
$ErrorActionPreference = 'Stop'
$setup = Join-Path $PSScriptRoot '..\dist\StickyReminderSetup.exe'
$root = Join-Path $env:TEMP ("sticky-setup-" + [guid]::NewGuid().ToString('N'))
$key = 'HKCU:\Software\StickyReminderSetupTest'
New-Item -ItemType Directory "$root\notes" | Out-Null
Set-Content "$root\notes\notes.json" '[]'
function Invoke-Setup($exe, $arguments) {
    $p = Start-Process $exe -ArgumentList ($arguments + @('/silent', '/testroot', "`"$root`"")) -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit(30000)) { $p.Kill(); throw "$exe timed out" }
    if ($p.ExitCode -ne 0) { throw "$exe exited with $($p.ExitCode)" }
}
try {
    Invoke-Setup $setup @()
    foreach ($f in 'app\StickyReminder.exe', 'app\uninstall.exe', 'startmenu.lnk', 'desktop.lnk') {
        if (-not (Test-Path "$root\$f")) { throw "Missing after install: $f" }
    }
    $built = (Get-FileHash (Join-Path $PSScriptRoot '..\StickyReminder.exe')).Hash
    if ((Get-FileHash "$root\app\StickyReminder.exe").Hash -ne $built) { throw 'Installed app differs from the build' }
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$root\desktop.lnk").TargetPath
    if ((Split-Path $link -Leaf) -ne 'StickyReminder.exe') { throw "Shortcut points to $link" }
    if (-not (Get-ItemProperty "$key\Run").StickyReminder) { throw 'Start-with-Windows entry missing' }
    if ((Get-ItemProperty "$key\Uninstall").DisplayName -ne 'Sticky Reminder') { throw 'Uninstall entry missing' }
    'PASS: install'

    Invoke-Setup "$root\app\uninstall.exe" @('/uninstall')
    Start-Sleep -Seconds 6
    foreach ($f in 'app', 'startmenu.lnk', 'desktop.lnk') {
        if (Test-Path "$root\$f") { throw "Left behind after uninstall: $f" }
    }
    if ((Get-ItemProperty "$key\Run" -ErrorAction SilentlyContinue).StickyReminder) { throw 'Start-with-Windows entry left behind' }
    if (Test-Path "$key\Uninstall") { throw 'Uninstall entry left behind' }
    if (-not (Test-Path "$root\notes\notes.json")) { throw 'Silent uninstall must keep notes' }
    'PASS: uninstall (notes kept)'
}
finally {
    if (Test-Path $key) { Remove-Item $key -Recurse -Force -Confirm:$false }
    Remove-Item $root -Recurse -Force -Confirm:$false
}
