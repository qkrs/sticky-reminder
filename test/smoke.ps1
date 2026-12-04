# Smoke test: runs the app on a temporary data folder, screenshots a ringing note and presses Done.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace T -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd); [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);'
[void][T.U]::SetProcessDPIAware()

$exe = Join-Path $PSScriptRoot '..\StickyReminder.exe'
$data = Join-Path $env:TEMP ("sticky-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $data | Out-Null
$due = (Get-Date).AddMinutes(-1)
$notes = @(
    @{ Id='a'; Text='Call the dentist'; X=200; Y=200; W=280; H=260; Color=0; OnTop=$true; RemindAt=$due.ToString("yyyy-MM-ddTHH:mm:ss"); Repeat='daily' },
    @{ Id='b'; Text="Groceries:`n- milk`n- eggs"; X=500; Y=200; W=260; H=240; Color=3; OnTop=$true; RemindAt=''; Repeat='' }
)
ConvertTo-Json $notes | Set-Content (Join-Path $data 'notes.json') -Encoding utf8

$p = Start-Process $exe -ArgumentList '--data', "`"$data`"" -PassThru
try {
    Start-Sleep -Seconds 4
    if ($p.HasExited) { throw "App exited early with code $($p.ExitCode)" }

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $mine = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
    $wins = $root.FindAll('Children', $mine)
    "Windows found: $($wins.Count)"
    $r = $null
    foreach ($w in $wins) {
        $b = $w.Current.BoundingRectangle
        if ($b.Width -gt 100) { if ($r) { $r = [System.Windows.Rect]::Union($r, $b) } else { $r = $b } }
    }
    $bmp = New-Object System.Drawing.Bitmap([int]$r.Width, [int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size)
    $shot = Join-Path $PSScriptRoot 'screenshot.png'
    $bmp.Save($shot); $g.Dispose(); $bmp.Dispose()
    "Screenshot: $shot"

    $byName = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Done')
    $done = $null
    foreach ($w in $wins) { if (-not $done) { $done = $w.FindFirst('Descendants', $byName) } }
    if (-not $done) { throw 'Done button not found: reminder did not ring' }
    $done.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 2

    $saved = Get-Content (Join-Path $data 'notes.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $a = $saved | Where-Object { $_.Id -eq 'a' }
    $expected = $due.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ss")
    if ($a.RemindAt -ne $expected) { throw "Daily reminder not advanced: got '$($a.RemindAt)', expected '$expected'" }
    "PASS: reminder rang, Done moved the daily reminder to $($a.RemindAt), notes saved ($(@($saved).Count))"

    # Desktop-only mode: the window must be owned by the desktop (Progman) and not topmost.
    $p.Kill(); $p.WaitForExit()
    $one = @(@{ Id='c'; Text='desk'; X=200; Y=200; W=260; H=240; Color=2; OnTop=$false; RemindAt=''; Repeat='' })
    ConvertTo-Json -InputObject $one | Set-Content (Join-Path $data 'notes.json') -Encoding utf8
    $p = Start-Process $exe -ArgumentList '--data', "`"$data`"" -PassThru
    Start-Sleep -Seconds 4
    $w = $root.FindFirst('Children', (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)))
    if (-not $w) { $w = $root.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id))) }
    if (-not $w) { throw 'Desktop-mode note window not found' }
    $h = [IntPtr]$w.Current.NativeWindowHandle
    if ([T.U]::GetWindow($h, 4) -ne [T.U]::FindWindow('Progman', [NullString]::Value)) { throw 'Note is not attached to the desktop' }
    if ([T.U]::GetWindowLong($h, -20) -band 8) { throw 'Desktop-mode note is still topmost' }
    'PASS: desktop-only note is attached to the desktop and not topmost'

    $second = Start-Process $exe -ArgumentList '--data', "`"$data`"" -PassThru
    if (-not $second.WaitForExit(5000)) { $second.Kill(); throw 'Second instance stayed open' }
    'PASS: second launch hands off to the running app'
}
finally {
    if (-not $p.HasExited) { $p.Kill() }
    Remove-Item -Recurse -Force $data -Confirm:$false
}
