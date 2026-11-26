# Optional helper for YOUR OWN PCs: opens PenKit automatically when the pen is plugged in.
# Windows 11 blocks autorun.inf from starting programs on USB drives, so this is the only reliable way.
# It registers a per-user scheduled task that runs at logon and watches for a drive labelled PENKIT.
# Run once on each PC (as the normal user). Remove with:  Unregister-ScheduledTask PenKitUsbHelper -Confirm:$false

$helperDir = "$env:LOCALAPPDATA\PenKitHelper"
New-Item -ItemType Directory -Force $helperDir | Out-Null
@'
Register-CimIndicationEvent -ClassName Win32_VolumeChangeEvent -SourceIdentifier penkit | Out-Null
while ($true) {
  $e = Wait-Event -SourceIdentifier penkit
  Remove-Event -SourceIdentifier penkit
  if ($e.SourceEventArgs.NewEvent.EventType -ne 2) { continue }   # 2 = device arrival
  Start-Sleep 2
  $drive = $e.SourceEventArgs.NewEvent.DriveName
  $vol = Get-Volume -DriveLetter $drive.TrimEnd(':') -ErrorAction SilentlyContinue
  if ($vol.FileSystemLabel -eq 'PENKIT' -and (Test-Path "$drive\PenKit.exe")) { Start-Process "$drive\PenKit.exe" }
}
'@ | Set-Content "$helperDir\watch.ps1" -Encoding UTF8

$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$helperDir\watch.ps1`""
$trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
Register-ScheduledTask -TaskName 'PenKitUsbHelper' -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
Start-ScheduledTask -TaskName 'PenKitUsbHelper'
"PenKit USB helper installed. Plug in the pen (label PENKIT) and PenKit will open (after the admin prompt)."
