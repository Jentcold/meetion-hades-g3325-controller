# Installs Hades Control for the current user:
#   %LOCALAPPDATA%\Programs\Hades Control\HadesControl.exe, a Start menu shortcut,
#   and (only if autostart is already on) points "start with Windows" at the installed copy.
# Settings stay where they are (%APPDATA%\HadesControl).
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'bin\HadesControlNative.exe'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Hades Control'
$exe = Join-Path $dir 'HadesControl.exe'

# close a running copy (the one built here, or an installed one being updated)
Get-Process -Name HadesControlNative, HadesControl -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Confirm:$false; $_.WaitForExit(5000) | Out-Null }

New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $src $exe -Force

$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Hades Control.lnk'
$sh = New-Object -ComObject WScript.Shell
$s = $sh.CreateShortcut($lnk)
$s.TargetPath = $exe; $s.Arguments = '--open'; $s.WorkingDirectory = $dir; $s.IconLocation = "$exe,0"
$s.Description = 'Hades Control'
$s.Save()

$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Get-ItemProperty $run -ErrorAction SilentlyContinue).HadesControl) {
    Set-ItemProperty $run -Name HadesControl -Value "`"$exe`" --tray"
    'Autostart now starts the installed copy.'
}

Start-Process $exe -ArgumentList '--open'
"Installed: $exe"
"Start menu: $lnk"
