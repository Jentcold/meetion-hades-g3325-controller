# Builds the native Hades Control with the C# compiler from the .NET SDK, against the .NET Framework 4.8
# that ships with Windows (nothing to download). Output: native\bin\HadesControlNative.exe
#   .\native\build.ps1          build the app
#   .\native\build.ps1 -Test    build and run the tests
param([switch]$Test, [string]$Out = 'HadesControlNative.exe')
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$sdk = (& dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.+)\]$', '$2\$1'
$csc = Join-Path $sdk 'Roslyn\bincore\csc.dll'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }
$refs = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions' |
    ForEach-Object { "-r:$fw\$_.dll" }
$bin = Join-Path $here 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null
$core = Get-ChildItem "$here\src" -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\src\\(UI|App)\\' } | ForEach-Object FullName
$common = @('-nologo', '-langversion:latest', '-nostdlib', '-nullable:disable', '-optimize+', '-warn:4', '-unsafe', '-nowarn:CS8632') + $refs

# Windows PowerShell mangles arguments with spaces, so the compiler gets them from a response file.
function Invoke-Csc([string[]]$argList) {
    $rsp = Join-Path $bin 'csc.rsp'
    ($argList | ForEach-Object { if ($_ -match '"') { $_ } elseif ($_ -match '[\s]') { $k, $v = $_ -split ':', 2; if ($_ -match '^-[a-z0-9]+:') { "$k" + ':"' + $v + '"' } else { '"' + $_ + '"' } } else { $_ } }) |
        Set-Content -Encoding utf8 $rsp
    & dotnet $csc -noconfig "@$rsp"
}

if ($Test) {
    $tests = Get-ChildItem "$here\tests" -Filter *.cs | ForEach-Object FullName
    Invoke-Csc ($common + @('-target:exe', "-out:$bin\HadesTests.exe") + $core + $tests)
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & "$bin\HadesTests.exe" $root
    exit $LASTEXITCODE
}

$all = Get-ChildItem "$here\src" -Recurse -Filter *.cs | ForEach-Object FullName
$res = Get-ChildItem "$here\art\out" -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -ne '.txt' } | ForEach-Object { '-resource:"' + $_.FullName + '",Hades.Art.' + $_.Name }
$icon = "$here\art\out\app.ico"
$iconArg = if (Test-Path $icon) { @("-win32icon:$icon") } else { @() }
Invoke-Csc ($common + @('-target:winexe', "-out:$bin\$Out") + $iconArg + $res + $all)
exit $LASTEXITCODE
