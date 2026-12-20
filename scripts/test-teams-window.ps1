# Run on an interactive Windows desktop with Windows PowerShell (STA).
# Use an isolated toolbar in this process; never starts audio capture or Teams.
dotnet build scripts/test-teams.cs -v:q
if ($LASTEXITCODE -ne 0) { throw 'Could not build Teams test' }
Add-Type -AssemblyName PresentationFramework
$window = New-Object Windows.Window
$button = New-Object Windows.Controls.Button
$window.Title = 'TranscrAI - UI Automation test'
$window.Width = 320
$window.Height = 120
$panel = New-Object Windows.Controls.StackPanel
$disabled = New-Object Windows.Controls.Button
[Windows.Automation.AutomationProperties]::SetAutomationId($disabled, 'hangup-button')
$disabled.Content = 'Inactive control'
$disabled.IsEnabled = $false
[void]$panel.Children.Add($disabled)
[void]$panel.Children.Add($button)
$window.Content = $panel
$main = New-Object Windows.Window
$main.Title = 'TranscrAI - main window without call'
$main.Width = 280
$main.Height = 90
$main.Show()
$window.Show()
function Assert-Toolbar($id, $enabled, $expected) {
    [Windows.Automation.AutomationProperties]::SetAutomationId($button, $id)
    $button.IsEnabled = $enabled
    $button.Content = $id
    $window.UpdateLayout()
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet', "run --file scripts/test-teams.cs --no-build -- $PID $expected")
    $start.UseShellExecute = $false
    $start.WorkingDirectory = (Get-Location).Path
    $process = [Diagnostics.Process]::Start($start)
    while (!$process.HasExited) {
        $window.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::Background, [action]{})
        [void]$process.WaitForExit(20)
    }
    if ($process.ExitCode -ne 0) { throw "Toolbar probe failed: $id ($expected), exit $($process.ExitCode)" }
    $process.Dispose()
}
try {
    Assert-Toolbar 'microphone-button' $true 'Idle'
    Assert-Toolbar 'hangup-button' $false 'Idle'
    Assert-Toolbar 'hangup-button' $true 'InCall'
    Assert-Toolbar 'hangup-main-btn' $true 'InCall'
    $window.WindowState = 'Minimized'
    Assert-Toolbar 'hangup-main-btn' $true 'InCall'
    Assert-Toolbar 'microphone-button' $true 'Idle'
} finally {
    $window.Close()
    $main.Close()
}
