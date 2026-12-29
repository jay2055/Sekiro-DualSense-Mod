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
foreach ($case in @(@(790010,0,$true,'Ready'),@(790010,50,$false,'Ready'),@(790010,100,$false,'Off'),@(202000,125,$true,'Launch'),@(202012,620,$false,'Catch'),@(202012,1200,$false,'Catch'),@(-1,1300,$false,'Off'))) {
    if ($g.Update($case[0],$case[1],$case[2]).ToString() -ne $case[3]) { throw 'L2 regression' }
}
$resistance = $a.GetType('ToolResistance')
$state = [Activator]::CreateInstance($resistance)
$update = $resistance.GetMethod('Update',36)
foreach ($case in @(@(70100,0,1),@(-1,50,1),@(-1,125,0),@(70100,150,1),@(110000,175,0))) {
    if ($update.Invoke($state,@([long]$case[0],[long]$case[1])) -ne $case[2]) { throw "R2 dropout $case" }
}
$reconnect = $a.GetType('Trigger').GetMethod('RetryDelay',40)
foreach ($case in @(@(0,125),@(1,250),@(2,500),@(3,1000),@(100,1000))) {
    if ($reconnect.Invoke($null,@([int]$case[0])) -ne $case[1]) { throw "USB retry $case" }
}
$movement = $a.GetType('MovementFeedback').GetMethod('Classify',40)
foreach ($case in @(@(201000,0),@(201107,0),@(201110,-1),@(201200,-1),@(213100,-1),@(213115,1),@(201055,2),@(201147,2),@(201300,3),@(201340,-1),@(202110,-1))) {
    if ($movement.Invoke($null,@([long]$case[0])) -ne $case[1]) { throw 'Movement mapping mismatch' }
}
$feedback = $a.GetType('PlayerFeedback')
$resource = $feedback.GetMethod('BuffResource',40)
$useClip = $feedback.GetMethod('IsUseClip',40)
foreach ($case in @(@(3350,250800),@(3360,250900),@(3370,251000),@(3380,251100),@(3390,251200),
    @(3400,250800),@(3410,250900),@(3420,251000),@(3430,251100),@(3440,251200),@(3450,251300))) {
    $id = $case[0]
    $want = if ($id -lt 3400) { 1000 } else { $id }
    if (!$useClip.Invoke($null,@([long]$case[1])) -or
        $resource.Invoke($null,@([long](0x40000000 + $id),[long]$case[1])) -ne $want) { throw "Buff resource $id" }
}
foreach ($case in @(@(3401,250800),@(3450,201000),@(3001,250005),@(3450,250800),@(3350,259000),
    @(3350,250000),@(3420,250800),@(3350,251300),@(3440,251300),@(3390,250800))) {
    if ($resource.Invoke($null,@([long](0x40000000 + $case[0]),[long]$case[1])) -ne -1) { throw 'Unexpected buff' }
}
foreach ($id in 3000,3300,3310,3320) {
    foreach ($clip in 250000,250001,250010,250011,250030,250031,250040,250041) {
        if (!$useClip.Invoke($null,@([long]$clip)) -or
            $resource.Invoke($null,@([long](0x40000000 + $id),[long]$clip)) -ne $id) { throw "Gourd $id clip $clip" }
    }
    foreach ($clip in 250005,250006,250015,250016,250035,250036,250045,250046) {
        if ($useClip.Invoke($null,@([long]$clip)) -or
            $resource.Invoke($null,@([long](0x40000000 + $id),[long]$clip)) -ne -1) { throw "Empty gourd clip $clip" }
    }
}
$actions = [Activator]::CreateInstance($feedback,@([int]$PID))
try {
    $motion = $feedback.GetMethod('Motion',36)
    foreach ($case in @(@(110020,0,'None'),@(110030,100,'Revive'),@(110031,200,'None'),
        @(0,300,'None'),@(213610032,2100,'None'),@(213610033,2200,'Revive'),
        @(50122900,2400,'Lightning'),@(50122901,2450,'None'),@(50308900,2500,'LightningEnd'),
        @(308901,2550,'None'),@(102930,2600,'Lightning'),@(102950,2650,'LightningEnd'),
        @(132910,2700,'Lightning'),@(0,2775,'None'),@(0,2800,'LightningEnd'))) {
        if ($motion.Invoke($actions,@([long]$case[0],[long]$case[1])).ToString() -ne $case[2]) {throw "Action mapping $case"}
    }
    $actions.SetOwner(100)
    if ($motion.Invoke($actions,@([long]110030,[long]3000)).ToString() -ne 'Revive') {throw 'Missing revival'}
    $actions.SetOwner(-1)
    $actions.SetOwner(100)
    if ($motion.Invoke($actions,@([long]110030,[long]3200)).ToString() -ne 'None') {throw 'Revival repeated after focus change'}
    $actions.SetOwner(200)
    if ($motion.Invoke($actions,@([long]111031,[long]3250)).ToString() -ne 'Revive') {throw 'New owner inherited revival cooldown'}
    $loot = $feedback.GetMethod('Loot',36)
    foreach ($case in @(@(500,$true,0,0,'None'),@(500,$true,0,210,'None'),@(505,$true,0,240,'Coin'),
        @(530,$false,0,300,'Coins'),@(550,$false,0,500,'None'),@(540,$true,0,1000,'None'),
        @(540,$true,0,1250,'None'),@(600,$true,250200,1300,'None'),@(600,$true,0,1410,'None'),
        @(-1,$true,0,1500,'None'),@(900,$true,0,1660,'None'),
        @(900,$true,0,1870,'None'),@(905,$true,-1,1895,'None'),@(905,$true,0,1920,'Coin'),
        @(-1,$true,0,1945,'None'),@(910,$true,0,1970,'Coins'),@(910,$true,0,1995,'None'),
        @(-1,$true,0,2020,'None'),@(950,$true,0,2200,'None'))) {
        if ($loot.Invoke($actions,@([long]$case[0],[bool]$case[1],[long]$case[2],[long]$case[3])).ToString() -ne $case[4]) {throw "Sen detection $case"}
    }
    $track = $feedback.GetMethod('TrackConsumable',36)
    $spent=$feedback.GetMethod('Spent',36)
    # Replay the same tracking and count checks used by SampleBuff.
    # Goods, current clip, recent use, ms, expected resource, count, expected haptic.
    foreach ($case in @(
        @(3000,201000,250010,0,3000,2,'None'),@(3000,201000,-1,25,3000,1,'Gourd'),
        @(3000,250011,-1,50,3000,1,'None'),@(3001,-1,-1,75,3000,0,'Gourd'),
        @(3001,-1,-1,1800,-1,-1,'None'),@(3300,250040,-1,2000,3300,3,'None'),
        @(3300,250045,250040,2025,-1,2,'None'),@(3440,251200,-1,3000,3440,2,'None'),
        @(3440,0,-1,3025,3440,-1,'None'),@(3440,0,-1,3050,3440,1,'Buff'),
        @(3020,250300,-1,3075,-1,-1,'None'),@(3450,251300,-1,4000,3450,2,'None'),
        @(3450,0,-1,4025,3450,1,'Confetti'),@(3450,0,-1,4050,3450,1,'None'),
        @(3350,250800,-1,5000,1000,10,'None'),@(-1,-1,-1,5025,1000,-1,'None'),
        @(3350,201000,-1,5050,1000,8,'Buff'),@(3350,201000,-1,5075,1000,8,'None'),
        @(3350,70400000,250800,5100,-1,7,'None'),@(3390,251200,-1,5200,1000,7,'None'),
        @(3390,259000,251200,5225,-1,6,'None'),@(3360,250900,-1,5300,1000,6,'None'),
        @(3360,-1,-1,5325,1000,-1,'None'),@(3360,250900,-1,5500,1000,4,'None'),
        @(3360,250900,-1,5525,1000,2,'Buff'),@(3370,251000,-1,5550,1000,0,'None')
    )) {
        $raw = if ($case[0] -lt 0) { -1 } else { 0x40000000 + $case[0] }
        $now = [long]$case[3]
        $tracked = $track.Invoke($actions,@([long]$raw,[long]$case[1],[long]$case[2],$now))
        if ($tracked -ne $case[4]) {throw "Tracked resource $tracked for $case"}
        if ($spent.Invoke($actions,@([int]$case[5],$now)).ToString() -ne $case[6]) {throw "Consumption haptic $case"}
    }
} finally {
    $actions.Dispose()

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
    $installedWorker = Join-Path $game 'SekiroDualSense.exe'
    $ntfs = ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($work))).DriveFormat -eq 'NTFS'
    if ($ntfs) {
        Set-Content -LiteralPath $installedWorker -Stream 'PreviousMetadata' -Value 'old'
        Set-Content -LiteralPath $worker -Stream 'CurrentMetadata' -Value 'current'
    }
    [void]$install.Invoke($mod,@())
    if ($ntfs) {
        $streams = (Get-Item -LiteralPath $installedWorker -Stream *).Stream
        if ('PreviousMetadata' -in $streams -or 'CurrentMetadata' -notin $streams) {
            throw 'Repair should preserve only the new helper metadata'
        }
    }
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
    'PASS: weapons, L2, movement, revival, lightning, sen, 4 gourds, 11 buffs, dropped samples, install, update, restore, conflict detection'
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolved).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path -Leaf $resolved) -match '^SekiroModTest-[a-f0-9]{32}$') { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

