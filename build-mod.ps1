[CmdletBinding()]
param([string]$CMake = 'cmake', [string]$DotNet = 'dotnet')

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    & $CMake -S src/native/fmod_probe -B build -A x64
    if ($LASTEXITCODE) { throw 'CMake configure failed' }
    & $CMake --build build --config Release --target fmodex64 SekiroPreview footsteps_test
    if ($LASTEXITCODE) { throw 'Native build failed' }
    & .\build\Release\footsteps_test.exe
    if ($LASTEXITCODE) { throw 'Footstep regression check failed' }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 /r:System.Drawing.dll /out:build\Release\SekiroDualSense.exe .\src\r2\R2Prototype.cs .\src\r2\GrappleMarker.cs
    if ($LASTEXITCODE) { throw 'Trigger worker build failed' }
    $stage = Join-Path $PSScriptRoot ('dist/stage-' + [Guid]::NewGuid().ToString('N'))
    & $DotNet publish src/gui/DualSenseHaptics.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $stage
    if ($LASTEXITCODE) { throw 'Installer build failed' }
    foreach ($entry in 'DualSenseSfxHaptics.exe','SekiroPreview.dll','proxy/fmodex64.dll','proxy/SekiroDualSense.exe') {
        if (!(Test-Path -LiteralPath (Join-Path $stage $entry) -PathType Leaf)) { throw "Missing $entry" }
    }
    Copy-Item -LiteralPath 'README.md','README.en.md','QUICKSTART.md','LICENSE' -Destination $stage
    $files = Get-ChildItem -LiteralPath $stage | Where-Object Extension -ne '.pdb'
    Compress-Archive -LiteralPath $files.FullName -DestinationPath 'dist/SekiroDualSense-v0.3.9-win-x64.zip' -Force
} finally { Pop-Location }
