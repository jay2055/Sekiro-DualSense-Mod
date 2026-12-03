[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$OriginalEngine, [string]$UpstreamProxy)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('SekiroModTest-' + [guid]::NewGuid().ToString('N'))
$game = Join-Path $work 'game'
$payload = Join-Path $work 'payload'
[void](New-Item -ItemType Directory $game,$payload)
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$worker = Join-Path $payload 'SekiroDualSense.exe'
$installer = Join-Path $work 'ModInstallTests.dll'
& $csc /nologo /optimize+ /platform:x64 /target:winexe /codepage:65001 "/out:$worker" /r:System.Drawing.dll (Join-Path $root 'src/r2/R2Prototype.cs') (Join-Path $root 'src/r2/GrappleMarker.cs')
if ($LASTEXITCODE) { throw 'Worker compilation failed' }
& $csc /nologo /target:library /codepage:65001 "/out:$installer" (Join-Path $root 'src/gui/ModInstall.cs')
if ($LASTEXITCODE) { throw 'Installer logic compilation failed' }
$a = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($worker))
$lookup = $a.GetType('Prosthetics').GetMethod('Profile',40)
$counts = 6,4,4,4,3,4,4,3,5,3
for ($family=0; $family -lt 10; ++$family) {
    for ($upgrade=0; $upgrade -lt $counts[$family]; ++$upgrade) {
        $id = [long](70000 + 1000*$family + 100*$upgrade)
        if ($lookup.Invoke($null,@($id)) -ne $family+1) { throw "Unrecognized tool $id" }
    }
}
foreach ($bad in -1,256,110000,70005,72400,79500) {
    if ($lookup.Invoke($null,@([long]$bad)) -ne 0) { throw "Unknown tool accepted: $bad" }
}
$g = [Activator]::CreateInstance($a.GetType('GrapplePulse'))
foreach ($case in @(@(790010,0,$true,'Ready'),@(790010,50,$false,'Off'),@(202000,100,$true,'Launch'),@(202012,620,$false,'Catch'),@(202012,1200,$false,'Catch'),@(-1,1300,$false,'Off'))) {
    if ($g.Update($case[0],$case[1],$case[2]).ToString() -ne $case[3]) { throw 'L2 regression' }
}
$movement = $a.GetType('MovementFeedback').GetMethod('Classify',40)
foreach ($case in @(@(201000,0),@(201107,0),@(201110,-1),@(201200,-1),@(213100,-1),@(213115,1),@(201055,2),@(201147,2),@(201300,3),@(201340,-1),@(202110,-1))) {
    if ($movement.Invoke($null,@([long]$case[0])) -ne $case[1]) { throw 'Movement mapping mismatch' }
}
$cadenceType = $a.GetType('SlowWalkCadence')
$gateType=$a.GetType('WalkStickGate')
$gate=[Activator]::CreateInstance($gateType)
$gateUpdate=$gateType.GetMethod('Update',36)
foreach ($case in @(@(0.03,$false),@(0.12,$false),@(0.13,$true),@(0.10,$true),@(0.84,$true),@(0.92,$true),@(0.97,$false),@(0.91,$false),@(0.86,$true),@(0.07,$false))) {
    if($gateUpdate.Invoke($gate,@([double]$case[0])) -ne $case[1]) { throw 'Stick hysteresis mismatch' }
}
foreach ($speed in @(0.0, 0.6)) {
    $cadence = [Activator]::CreateInstance($cadenceType)
    $update = $cadenceType.GetMethod('Update',36)
    $steps = 0
    for ($ms=0; $ms -le 2000; $ms+=25) {
        if ($update.Invoke($cadence,@([single]($speed*$ms/1000),[single]0,[single]0,[long]$ms))) {++$steps}
    }
    if (($speed -eq 0.6 -and $steps -ne 3) -or ($speed -ne 0.6 -and $steps -ne 0)) { throw 'Slow walk cadence mismatch' }
}
$testType = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($installer)).GetType('DualSenseSfxHaptics.ModInstall')
$mod = $testType.GetConstructors(36)[0].Invoke(@([string]$game,[string]$payload))
$install = $testType.GetMethod('Install',36)
$uninstall = $testType.GetMethod('Uninstall',36)
$active = Join-Path $game 'fmodex64.dll'
$backup = Join-Path $game 'fmodex64_orig.dll'
$proxy = Join-Path $payload 'fmodex64.dll'
[IO.File]::WriteAllText((Join-Path $game 'sekiro.exe'),'fixture')
[IO.File]::WriteAllText($proxy,'test proxy')
try {
    Copy-Item -LiteralPath $OriginalEngine -Destination $active
    $originalHash = (Get-FileHash $active).Hash
    [void]$install.Invoke($mod,@())
    [void]$install.Invoke($mod,@())
    if ((Get-FileHash $backup).Hash -ne $originalHash -or (Get-FileHash $active).Hash -ne (Get-FileHash $proxy).Hash) {throw 'Install mismatch'}
    [IO.File]::AppendAllText($proxy,' changed')
    [void]$install.Invoke($mod,@())
    [void]$uninstall.Invoke($mod,@())
    if ((Get-FileHash $active).Hash -ne $originalHash -or (Test-Path (Join-Path $game 'SekiroDualSense.exe'))) {throw 'Restore mismatch'}
    if ($UpstreamProxy) {
        Copy-Item -LiteralPath $UpstreamProxy -Destination $active -Force
        [void]$install.Invoke($mod,@())
        [void]$uninstall.Invoke($mod,@())
        if ((Get-FileHash $active).Hash -ne $originalHash) {throw 'Upstream restore mismatch'}
    }
    [IO.File]::WriteAllText($active,'foreign')
    $rejected = $false
    try { [void]$install.Invoke($mod,@()) } catch { $rejected = $true }
    if (!$rejected -or [IO.File]::ReadAllText($active) -ne 'foreign') { throw 'Foreign proxy was overwritten' }
    'PASS: 40 weapon IDs, unknown slots, L2 transitions, fresh install, repair, package update, restore and conflict detection'
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolved).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path -Leaf $resolved) -match '^SekiroModTest-[a-f0-9]{32}$') { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

