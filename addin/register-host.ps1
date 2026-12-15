# Registers the sw-mcp in-process host (SwMcpHost.dll) as a SOLIDWORKS add-in on this machine.
# Run it yourself from an ELEVATED PowerShell (Run as administrator); sw-mcp never runs it:
#   powershell -NoProfile -ExecutionPolicy Bypass -File <sw-mcp folder>\register-host.ps1 -Dll <sw-mcp folder>\SwMcpHost.dll [-LoadAtStartup]
# build.ps1 copies this script beside sw-mcp.exe, and sw-mcp's own hint prints that line with this host's folder filled in. Without
# -Dll it takes SwMcpHost.dll beside the script, else %USERPROFILE%\sw-mcp\SwMcpHost.dll of the account that elevated (which may not
# be the account that runs SOLIDWORKS: pass -Dll).
# It loads nothing into SOLIDWORKS; afterwards sw_session action load_host loads the host into the running SOLIDWORKS.
#
# What it writes (the same registration the 2026-12-10 probe add-in used):
#   - the COM class, with Framework64 RegAsm /codebase: HKLM\SOFTWARE\Classes\CLSID\{DB1473F5-...}, ProgId SwMcp.Host, CodeBase = the DLL
#   - HKLM\SOFTWARE\SolidWorks\AddIns\{DB1473F5-...}: (Default) DWORD 0 (not loaded at start-up), Title, Description
#   - with -LoadAtStartup: HKCU\Software\SolidWorks\AddInsStartup\{DB1473F5-...} (Default) DWORD 1, so SOLIDWORKS loads the host
#     when it starts. HKCU is the account this elevated PowerShell runs as: elevate the same account that runs SOLIDWORKS.
# Run it again after build.ps1 put a new SwMcpHost.dll in place, or after moving the DLL. Undo: unregister-host.ps1.
#
# Native programs (RegAsm) are judged by their exit code only: their stderr (RegAsm's RA0000 "unsigned assembly" warning) must not
# abort the script when its output is captured, which Windows PowerShell 5.1 does under $ErrorActionPreference 'Stop'. Registry
# keys are read and written with the .NET registry API in the 64-bit view, never through reg.exe.
param([string]$Dll = $(if (Test-Path (Join-Path $PSScriptRoot 'SwMcpHost.dll')) { Join-Path $PSScriptRoot 'SwMcpHost.dll' } else { Join-Path $env:USERPROFILE 'sw-mcp\SwMcpHost.dll' }), [switch]$LoadAtStartup)
$ErrorActionPreference = 'Stop'
$guid = '{DB1473F5-AF7B-48DE-BFB8-0716509ABC1E}'   # HostIds.AddinClsid in shared\ScriptRunner.cs
$addins = "SOFTWARE\SolidWorks\AddIns\$guid"        # HKLM
$clsid = "SOFTWARE\Classes\CLSID\$guid\InprocServer32" # HKLM, written by RegAsm
$startup = "Software\SolidWorks\AddInsStartup\$guid" # HKCU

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
$Dll = [IO.Path]::GetFullPath($Dll)
if (-not (Test-Path $Dll)) { throw "Not found: $Dll (build first: build.ps1)" }
foreach ($d in 'SolidWorks.Interop.sldworks.dll', 'SolidWorks.Interop.swconst.dll', 'SolidWorks.Interop.swpublished.dll') {
  if (-not (Test-Path (Join-Path (Split-Path $Dll) $d))) { throw "$d must be next to $Dll (build.ps1 copies it there)" }
}
if (Test-Path (Join-Path (Split-Path $Dll) 'host-pending\SwMcpHost.dll')) { Write-Warning "A newer host waits in host-pending (SOLIDWORKS still had the old one loaded at the last build). Registering $Dll; run build.ps1 after SOLIDWORKS exits, then this script again." }

$regasm = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe'
"RegAsm /codebase $Dll   (its RA0000 warning about the unsigned assembly is expected)"
$rc = Invoke-Native $regasm @($Dll, '/codebase', '/nologo')
if ($rc -ne 0) { throw "RegAsm failed ($rc)" }

# The add-in's register function writes the AddIns key too; this makes sure, and keeps a (Default) the user already chose.
$hklm = Open-Hive LocalMachine; $hkcu = Open-Hive CurrentUser
$k = $hklm.CreateSubKey($addins)
try {
  if ($null -eq $k.GetValue('')) { $k.SetValue('', 0, [Microsoft.Win32.RegistryValueKind]::DWord) }
  $k.SetValue('Title', 'sw-mcp in-process host', [Microsoft.Win32.RegistryValueKind]::String)
  $k.SetValue('Description', 'Runs sw-mcp sw_exec scripts inside SOLIDWORKS, one call per script. Safe to remove (addin\unregister-host.ps1).', [Microsoft.Win32.RegistryValueKind]::String)
} finally { $k.Close() }
if ($LoadAtStartup) {
  $s = $hkcu.CreateSubKey($startup); try { $s.SetValue('', 1, [Microsoft.Win32.RegistryValueKind]::DWord) } finally { $s.Close() }
  "SOLIDWORKS will load the host at start-up (for $env:USERNAME)."
}

"--- registered:"
$k = $hklm.OpenSubKey($addins)
if ($null -eq $k) { throw "HKLM\$addins is missing after registration" }
"HKLM\$addins  (Default)=$($k.GetValue(''))  Title=$($k.GetValue('Title'))"; $k.Close()
$c = $hklm.OpenSubKey($clsid)
if ($null -eq $c) { throw "RegAsm reported success but HKLM\$clsid is missing" }
"HKLM\$clsid  CodeBase=$($c.GetValue('CodeBase'))  Assembly=$($c.GetValue('Assembly'))"; $c.Close()
if ($LoadAtStartup) { $s = $hkcu.OpenSubKey($startup); "HKCU\$startup  (Default)=$(if ($s) { $s.GetValue('') } else { 'MISSING' })"; if ($s) { $s.Close() } }
"Next: in sw-mcp, sw_session action load_host (or restart SOLIDWORKS if -LoadAtStartup was given)."
