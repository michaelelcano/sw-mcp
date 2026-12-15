# Builds sw-mcp.exe and the in-process host add-in SwMcpHost.dll with the compiler that ships with Windows (.NET Framework 4.x).
# Run inside the Windows VM. Nothing is registered or loaded into SOLIDWORKS here (addin\register-host.ps1 registers the host,
# elevated; sw_session action load_host loads it).
#
# csc takes an assembly's simple name from the /out file name, and records the PDB under that name too. So both are compiled under
# their final file names (sw-mcp.exe = assembly 'sw-mcp', SwMcpHost.dll = assembly 'SwMcpHost', which COM activation through the
# registered Assembly= value relies on) into the folder build-stage, and moved from there.
#
# SwMcpHost.dll is rebuilt only when addin\*.cs or shared\*.cs changed, or with -ForceHost (needed after changing its compile line
# here). While SOLIDWORKS has the host loaded the DLL is locked until SOLIDWORKS exits (a .NET assembly cannot be unloaded), so a new build waits in the folder
# host-pending (same file name) and is moved into place by the next build that finds the old file free.
#
# Any Windows host and user (docs/DESIGN.md 4.14): paths come from the environment, and the SOLIDWORKS interop is the newest one
# installed (an upgrade can leave two install trees), or the folder given with -SwRedist. Its folder and version are printed and kept
# in interop-version.txt; a new version rebuilds the host. register-host.ps1 and unregister-host.ps1 are copied beside sw-mcp.exe.
# This script never writes or deletes sw-mcp.json (the host facts file beside sw-mcp.exe); the installer or the user writes it.
param([string]$Out = "$env:USERPROFILE\sw-mcp", [switch]$ForceHost, [string]$SwRedist)
$ErrorActionPreference = 'Stop'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'

# The interop folder of one api\redist: its first subfolder holding the interop (CLR2 in SOLIDWORKS installs), which is what this
# script used before it compared versions, else redist itself. -SwRedist names the folder to use as it is.
function Get-InteropDir($redistDir) {
  $sub = @(Get-ChildItem -LiteralPath $redistDir.FullName -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Where-Object { Test-Path (Join-Path $_.FullName 'SolidWorks.Interop.sldworks.dll') }) | Select-Object -First 1
  if ($sub) { return $sub }
  if (Test-Path (Join-Path $redistDir.FullName 'SolidWorks.Interop.sldworks.dll')) { return $redistDir }
  return $null
}
function Get-DllVersion([string]$file) {
  $vi = (Get-Item -LiteralPath $file).VersionInfo
  New-Object Version $vi.FileMajorPart, $vi.FileMinorPart, $vi.FileBuildPart, $vi.FilePrivatePart
}
$pf = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
if ($SwRedist) { $dirs = @(Get-Item -LiteralPath $SwRedist) }
else {
  $dirs = @(Get-Item (Join-Path $pf 'Dassault Systemes\*\SOLIDWORKS\api\redist'), (Join-Path $pf 'SOLIDWORKS Corp\SOLIDWORKS\api\redist') -ErrorAction SilentlyContinue |
    ForEach-Object { Get-InteropDir $_ } | Where-Object { $_ })
}
$redist = $dirs | Where-Object { Test-Path (Join-Path $_.FullName 'SolidWorks.Interop.sldworks.dll') } |
  Sort-Object { Get-DllVersion (Join-Path $_.FullName 'SolidWorks.Interop.sldworks.dll') } -Descending | Select-Object -First 1
if (-not $redist) { throw 'SOLIDWORKS interop (SolidWorks.Interop.sldworks.dll under api\redist) not found; pass -SwRedist <folder>' }
$iv = (Get-DllVersion (Join-Path $redist.FullName 'SolidWorks.Interop.sldworks.dll')).ToString()
"SOLIDWORKS interop: $($redist.FullName) ($iv)"
if (@($dirs).Count -gt 1) { "  (other interop folders found: $((@($dirs) | Where-Object { $_.FullName -ne $redist.FullName } | ForEach-Object { $_.FullName }) -join ', '))" }
New-Item -ItemType Directory -Force $Out | Out-Null
$ivFile = Join-Path $Out 'interop-version.txt'
$ivOld = if (Test-Path $ivFile) { (Get-Content $ivFile -Raw).Trim() } else { '' }
$stage = Join-Path $Out 'build-stage'; $pending = Join-Path $Out 'host-pending'
New-Item -ItemType Directory -Force $stage | Out-Null

# Interop assemblies, copied only when they differ: a copy in use by sw-mcp or by SOLIDWORKS (through the host) is locked.
foreach ($d in 'SolidWorks.Interop.sldworks.dll', 'SolidWorks.Interop.swconst.dll', 'SolidWorks.Interop.swpublished.dll') {
  $s = Get-Item (Join-Path $redist.FullName $d); $t = Join-Path $Out $d
  if ((Test-Path $t) -and ((Get-Item $t).Length -eq $s.Length) -and ((Get-Item $t).LastWriteTimeUtc -eq $s.LastWriteTimeUtc)) { continue }
  try { Copy-Item $s.FullName $t -Force }
  catch {
    if (-not (Test-Path $t)) { throw }
    $inUse = (Get-DllVersion $t).ToString(); $wanted = (Get-DllVersion $s.FullName).ToString()
    if ($inUse -ne $wanted) { throw "$d $inUse in $Out is in use (a running sw-mcp.exe, or SOLIDWORKS with the host loaded) but SOLIDWORKS now has $wanted. Close the Claude sessions using sw-mcp and exit SOLIDWORKS, then build again." }
    Write-Warning "$d differs from the SOLIDWORKS copy but is in use; kept the old one, the same version $inUse ($($_.Exception.Message))"
  }
}
# A missing record is written without forcing a host rebuild; a recorded version that differs rebuilds the host below.
Set-Content $ivFile $iv -Encoding ASCII
# Leftovers of the earlier '.new' naming (their assembly names were 'sw-mcp.new' and 'SwMcpHost.new').
foreach ($f in 'sw-mcp.new.exe', 'sw-mcp.new.pdb', 'SwMcpHost.new.dll', 'SwMcpHost.new.pdb') {
  $p = Join-Path $Out $f; if (Test-Path $p) { try { Remove-Item $p -Force } catch { Write-Warning "could not remove $p ($($_.Exception.Message))" } }
}
$shared = @(Get-ChildItem (Join-Path $PSScriptRoot 'shared') -Filter *.cs)

# A running sw-mcp.exe (the MCP server of an open Claude session) cannot be overwritten or deleted, but Windows lets a running
# executable be renamed. So a locked target is renamed to <name>.old<n> and the new file put in its place; the running server keeps
# its old copy until it restarts. Leftover .old files are deleted here once nothing holds them.
function Move-IntoPlace([string]$src, [string]$dst) {
  try { Move-Item $src $dst -Force; return }
  catch {
    if (-not (Test-Path $dst)) { throw }
    $n = 0; do { $n++; $aside = "$dst.old$n" } while (Test-Path $aside)
    Rename-Item $dst (Split-Path $aside -Leaf)
    Move-Item $src $dst -Force
    Write-Warning "$(Split-Path $dst -Leaf) was in use: the running copy is now $(Split-Path $aside -Leaf) (removed by a later build once it is free). Restart the MCP server to use the new build."
  }
}
foreach ($old in @(Get-ChildItem $Out -Filter 'sw-mcp.*.old*' -ErrorAction SilentlyContinue)) {
  try { Remove-Item $old.FullName -Force -ErrorAction Stop } catch { } # still running: next build
}

# ---- sw-mcp.exe
# The modeling library lib\*.cs (namespace SwLib) is compiled into sw-mcp.exe (sw_inspect reads sketches with it) and embedded as
# resources SwLib.<file>.cs, from which sw_exec compiles it into every script.
$lib = @(Get-ChildItem (Join-Path $PSScriptRoot 'lib') -Filter *.cs)
# The sw_guide topics written as files (docs\guide\<topic>.md, DESIGN H1) are embedded as resources Guide.<topic>.md.
$guide = @(Get-ChildItem (Join-Path $PSScriptRoot 'docs\guide') -Filter *.md -ErrorAction SilentlyContinue)
$guideNeed = 'sketch', 'parameters', 'features', 'pick', 'checks', 'api-quirks', 'recipes', 'assemblies', 'cabinets', 'fasteners', 'vendor-parts'   # src/Guide.cs GuideTopicNames, the file topics
$guideMissing = @($guideNeed | Where-Object { -not (Test-Path (Join-Path $PSScriptRoot "docs\guide\$_.md")) })
if ($guideMissing.Count -gt 0) { throw "docs\guide is missing $($guideMissing -join ', ') (.md): sw_guide would list topics it cannot serve. Copy the whole source folder." }
Get-ChildItem $stage -Filter 'sw-mcp.*' | Remove-Item -Force
& $csc /nologo /target:exe /platform:x64 /optimize+ /debug:pdbonly /warn:1 "/out:$(Join-Path $stage 'sw-mcp.exe')" `
  "/r:$Out\SolidWorks.Interop.sldworks.dll" "/r:$Out\SolidWorks.Interop.swconst.dll" `
  "/lib:$fw\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll /r:System.Core.dll `
  ($lib | ForEach-Object { "/resource:$($_.FullName),SwLib.$($_.Name)" }) `
  ($guide | ForEach-Object { "/resource:$($_.FullName),Guide.$($_.Name)" }) `
  (@(Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs) + $shared + $lib | ForEach-Object { $_.FullName })
if ($LASTEXITCODE -ne 0) { throw "compile of sw-mcp.exe failed ($LASTEXITCODE)" }
Move-IntoPlace (Join-Path $stage 'sw-mcp.exe') (Join-Path $Out 'sw-mcp.exe')
Move-IntoPlace (Join-Path $stage 'sw-mcp.pdb') (Join-Path $Out 'sw-mcp.pdb')
"built $Out\sw-mcp.exe"
# The library must also compile the way sw_exec compiles it: inside a script, with the script wrapper's usings.
$probe = Join-Path $stage 'lib-check.cs'
Set-Content $probe 'print(Ctx.N(SwLib.Ctx.M(1500)));' -Encoding UTF8
$check = & (Join-Path $Out 'sw-mcp.exe') compile $probe 2>&1
if ($LASTEXITCODE -ne 0) { $check; throw "the modeling library does not compile inside a script" }
Remove-Item $probe -Force
"library compiles inside a script"

# ---- SwMcpHost.dll
$dll = Join-Path $Out 'SwMcpHost.dll'; $pdll = Join-Path $pending 'SwMcpHost.dll'
$hostSrc = @(Get-ChildItem (Join-Path $PSScriptRoot 'addin') -Filter *.cs) + $shared
$newest = (@($hostSrc) | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc # changed host flags here need -ForceHost
$have = @($dll, $pdll) | Where-Object { Test-Path $_ } | ForEach-Object { (Get-Item $_).LastWriteTimeUtc } | Sort-Object -Descending | Select-Object -First 1
$stale = $ForceHost -or -not $have -or ($have -lt $newest) -or ($ivOld -ne '' -and $ivOld -ne $iv) # a new interop version needs a new host
if ($stale) {
  Get-ChildItem $stage -Filter 'SwMcpHost.*' | Remove-Item -Force
  & $csc /nologo /target:library /platform:x64 /optimize+ /debug:pdbonly /warn:1 "/out:$(Join-Path $stage 'SwMcpHost.dll')" `
    "/r:$Out\SolidWorks.Interop.sldworks.dll" "/r:$Out\SolidWorks.Interop.swconst.dll" "/r:$Out\SolidWorks.Interop.swpublished.dll" `
    /r:System.Web.Extensions.dll `
    ($hostSrc | ForEach-Object { $_.FullName })
  if ($LASTEXITCODE -ne 0) { throw "compile of SwMcpHost.dll failed ($LASTEXITCODE)" }
  New-Item -ItemType Directory -Force $pending | Out-Null
  Move-Item (Join-Path $stage 'SwMcpHost.dll') $pdll -Force
  Move-Item (Join-Path $stage 'SwMcpHost.pdb') (Join-Path $pending 'SwMcpHost.pdb') -Force
}
if ((Test-Path $pdll) -and (Test-Path $dll) -and ((Get-Item $pdll).LastWriteTimeUtc -le (Get-Item $dll).LastWriteTimeUtc)) { Remove-Item (Join-Path $pending 'SwMcpHost.*') -Force } # stale leftover
if (Test-Path $pdll) {
  try {
    Move-Item $pdll $dll -Force
    if (Test-Path (Join-Path $pending 'SwMcpHost.pdb')) { try { Move-Item (Join-Path $pending 'SwMcpHost.pdb') (Join-Path $Out 'SwMcpHost.pdb') -Force } catch { Write-Warning "SwMcpHost.pdb is in use; the old one stays ($($_.Exception.Message))" } }
    "built $dll"
  } catch {
    Write-Warning "SwMcpHost.dll is in use (loaded in SOLIDWORKS until it exits). The new host waits in $pending; the next build after SOLIDWORKS restarts moves it into place."
  }
} else { "$dll is up to date" }

# The register scripts beside sw-mcp.exe: the hint sw-mcp gives when the host is not registered (Host.RegisterHint) names this copy.
Copy-Item (Join-Path $PSScriptRoot 'addin\register-host.ps1'), (Join-Path $PSScriptRoot 'addin\unregister-host.ps1') $Out -Force
"copied register-host.ps1 and unregister-host.ps1 to $Out"
