$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('SekiroIcons-' + [guid]::NewGuid().ToString('N'))
$game = Join-Path $work 'game'
$pkg = Join-Path $work 'payload'
$files = 'dinput8.dll','modengine.ini','mods/menu/hi/01_common.tpf.dcx'
try {
    [void](New-Item -Type Directory $game,(Join-Path $pkg 'mods/menu/hi') -Force)
    [IO.File]::WriteAllText((Join-Path $game 'sekiro.exe'),'fixture')
    foreach ($file in $files) { [IO.File]::WriteAllText((Join-Path $pkg $file),'original payload') }
    $dll = Join-Path $work 'test.dll'
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:library /codepage:65001 "/out:$dll" (Join-Path $root 'src/gui/ModInstall.cs') (Join-Path $root 'src/gui/IconInstall.cs')
    if ($LASTEXITCODE) { throw 'Compile failed' }
    $type = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll)).GetType('DualSenseSfxHaptics.IconInstall')
    $obj = $type.GetConstructors(36)[0].Invoke(@([string]$game,[string]$pkg))
    function Install { [void]$type.GetMethod('Install',36).Invoke($obj,@()) }
    function Uninstall { [void]$type.GetMethod('Uninstall',36).Invoke($obj,@()) }
    function AssertConflict { try { Install } catch { if ($_.Exception.GetBaseException().Message -match 'modengine.ini') { return }; throw }; throw 'Expected conflict' }
    $shared = Join-Path $game $files[0]
    $ini = Join-Path $game $files[1]
    $texture = Join-Path $game $files[2]
    $receipt = Join-Path $game 'SekiroDualSense.icons'
    Copy-Item (Join-Path $pkg $files[0]) $shared
    [IO.File]::WriteAllText($ini,'other mod')
    AssertConflict
    if ((Test-Path $receipt) -or (Test-Path $texture) -or [IO.File]::ReadAllText($ini) -ne 'other mod') { throw 'Conflict altered installation' }
    [IO.File]::Delete($ini)
    Install
    Install
    [IO.File]::WriteAllText((Join-Path $pkg $files[1]),'new payload')
    [IO.File]::WriteAllText($ini,'user edit')
    AssertConflict
    Uninstall
    if (!(Test-Path $shared) -or [IO.File]::ReadAllText($ini) -ne 'user edit' -or (Test-Path $texture)) { throw 'Uninstall ownership mismatch' }
    [IO.File]::Delete($ini)
    Install
    [IO.File]::WriteAllText((Join-Path $pkg $files[1]),'next version')
    Install
    [IO.File]::Delete($texture)
    Install
    if (!(Test-Path $texture) -or [IO.File]::ReadAllText($ini) -ne 'next version') { throw 'Update/repair failed' }
    Uninstall
    'PASS shared file, conflict, repeat install, modified file, update, repair, uninstall'
} finally {
    if ((Split-Path -Parent $work).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path -Leaf $work) -match '^SekiroIcons-[a-f0-9]{32}$' -and (Test-Path $work)) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
