# Removes the registration written by register-host.ps1. Run it yourself from an ELEVATED PowerShell (Run as administrator):
#   powershell -NoProfile -ExecutionPolicy Bypass -File <sw-mcp folder>\unregister-host.ps1 -Dll <sw-mcp folder>\SwMcpHost.dll
# Without -Dll it takes SwMcpHost.dll beside the script (build.ps1 copies both scripts beside sw-mcp.exe), else
# %USERPROFILE%\sw-mcp\SwMcpHost.dll of the account that elevated.
# A host that SOLIDWORKS has loaded keeps running until sw_session action unload_host or until SOLIDWORKS exits; unload it first.
#
# Every key is checked and removed with the .NET registry API (64-bit view): no reg.exe, whose "key not found" on stderr would abort
# the script under $ErrorActionPreference 'Stop' in Windows PowerShell 5.1. RegAsm is judged by its exit code only.
param([string]$Dll = $(if (Test-Path (Join-Path $PSScriptRoot 'SwMcpHost.dll')) { Join-Path $PSScriptRoot 'SwMcpHost.dll' } else { Join-Path $env:USERPROFILE 'sw-mcp\SwMcpHost.dll' }))
$ErrorActionPreference = 'Stop'
$guid = '{DB1473F5-AF7B-48DE-BFB8-0716509ABC1E}'   # HostIds.AddinClsid in shared\ScriptRunner.cs

function Invoke-Native([string]$Exe, [string[]]$Arguments) {
  if (-not (Test-Path -LiteralPath $Exe)) { throw "Not found: $Exe" }
  $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  $global:LASTEXITCODE = -1
  try { & $Exe @Arguments 2>&1 | ForEach-Object { "  $_" } | Out-Host; return $global:LASTEXITCODE }
  finally { $ErrorActionPreference = $old }
}
function Open-Hive([Microsoft.Win32.RegistryHive]$Hive) { [Microsoft.Win32.RegistryKey]::OpenBaseKey($Hive, [Microsoft.Win32.RegistryView]::Registry64) }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Run this from an elevated PowerShell (Run as administrator): RegAsm and HKLM need it.' }

$regasm = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe'
if (Test-Path $Dll) {
  $rc = Invoke-Native $regasm @([IO.Path]::GetFullPath($Dll), '/unregister', '/nologo')
  if ($rc -ne 0) { Write-Warning "RegAsm /unregister failed ($rc); removing the keys by hand" }
} else { Write-Warning "$Dll not found; removing the keys by hand" }

# Whatever RegAsm (or a missing DLL) left behind; a key that is already gone is skipped.
$hklm = Open-Hive LocalMachine; $hkcu = Open-Hive CurrentUser
$keys = @(
  [pscustomobject]@{ Hive = $hklm; Name = 'HKLM'; Path = "SOFTWARE\Classes\CLSID\$guid" },
  [pscustomobject]@{ Hive = $hklm; Name = 'HKLM'; Path = 'SOFTWARE\Classes\SwMcp.Host' },
  [pscustomobject]@{ Hive = $hklm; Name = 'HKLM'; Path = "SOFTWARE\SolidWorks\AddIns\$guid" },
  [pscustomobject]@{ Hive = $hkcu; Name = 'HKCU'; Path = "Software\SolidWorks\AddInsStartup\$guid" })
foreach ($k in $keys) {
  $h = $k.Hive.OpenSubKey($k.Path)
  if ($null -eq $h) { "already gone: $($k.Name)\$($k.Path)"; continue }
  $h.Close()
  try { $k.Hive.DeleteSubKeyTree($k.Path, $false); "removed $($k.Name)\$($k.Path)" }
  catch { Write-Warning "could not remove $($k.Name)\$($k.Path): $($_.Exception.Message)" }
}
"--- check:"
$left = 0
foreach ($k in $keys) {
  $h = $k.Hive.OpenSubKey($k.Path)
  if ($null -eq $h) { "gone: $($k.Name)\$($k.Path)" } else { $h.Close(); $left++; "STILL PRESENT: $($k.Name)\$($k.Path)" }
}
if ($left -gt 0) { Write-Warning "$left key(s) are still present" } else { "SwMcpHost is unregistered." }
