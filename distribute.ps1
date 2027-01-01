# Package the demo by default. Never zip the working dist directory or reuse a previous staging tree.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$previousMode = $env:DROIDPUB_OFFLINE_TEST
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $app = 'DroidPub - Chip Maker'
    $name = "DroidPub-Chip-Maker-0.3.1-alpha.5-Windows"
    $work = Join-Path $PWD ('.build\pack-' + [guid]::NewGuid().ToString('N').Substring(0,10))
    $build = Join-Path $work 'source'
    $root = Join-Path $build "dist\$app"
    $release = Join-Path $PWD "dist\$name.zip"
    foreach ($dir in @('dist',$build,"$build\ui","$build\tools","$build\docs")) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    # Allowlist release inputs. Personal media, user projects, optional programs,
    # test outputs and local settings must not flow into the default package.
    $sources = 'Project.cs','Audio.cs','AudioWorker.cs','Desktop.cs','SetupCheck.cs','Programmer.cs','WinUsbSpi.cs','Sp5.cs','ManagedSp5.cs','Rom.cs'
    Copy-Item -LiteralPath $sources -Destination $build
    Copy-Item -LiteralPath 'library.json','make-media.js','README.md','build.ps1','app.manifest','DroidPub.ico' -Destination $build
    Copy-Item -LiteralPath 'ui\index.html','ui\editor.js','ui\desktop.js','ui\console.css','ui\desktop.css','ui\mark.svg','ui\bb.svg','ui\rc.svg' -Destination "$build\ui"
    Copy-Item -LiteralPath 'docs\Dependencies.md','docs\Sp5.md' -Destination "$build\docs"
    Copy-Item -LiteralPath 'tools\Examples.cs' -Destination "$build\tools"
    if (Test-Path 'vendor\WebView2Loader.dll') {
        New-Item -ItemType Directory -Path "$build\vendor" | Out-Null
        Copy-Item -LiteralPath 'vendor\Microsoft.Web.WebView2.Core.dll','vendor\Microsoft.Web.WebView2.WinForms.dll','vendor\WebView2Loader.dll','vendor\LICENSE.txt','vendor\NOTICE.txt' -Destination "$build\vendor"
    }
    Copy-Item -LiteralPath 'Start Here.html' -Destination $build
    & "$build\build.ps1" -EncodeDemo
    # Stage only the runtime and end-user documentation. Build instructions live in Git.
    $package = Join-Path $work $name
    New-Item -ItemType Directory -Path $package | Out-Null
    foreach ($file in @("$app.exe",'CheckSetup.exe','ChipAudio.exe','DroidPub.Sp5.dll','DroidPub.Programmer.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','NOTICE.txt','LICENSE.txt','Start Here.html','ui','media','docs')) {
        Copy-Item -LiteralPath "$root\$file" -Destination $package -Recurse
    }
    if (Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object Extension -In '.png','.bin','.geax','.ico','.dchip') {
        throw 'Unexpected personal content in the Windows package.'
    }
    if (![IO.File]::ReadAllText("$package\ui\library.js").Contains('demoPack=true')) {throw 'Missing demo marker.'}
    $archive = Join-Path $work 'release.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($package,$archive,[IO.Compression.CompressionLevel]::Optimal,$true)
    $expanded = Join-Path $work 'extracted'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$expanded)
    $check = Join-Path $expanded $name
    foreach ($f in Get-ChildItem -LiteralPath $package -File -Recurse) {
        $relative = $f.FullName.Substring($package.Length + 1)
        if ((Get-FileHash -LiteralPath $f.FullName).Hash -ne (Get-FileHash -LiteralPath "$check\$relative").Hash) {
            throw "Damaged file in ZIP. Check $relative."
        }
    }
    # Exercise exactly the packaged files with the optional audio tools unavailable.
    $env:DROIDPUB_OFFLINE_TEST = '1'
    $report = Join-Path $work 'report.txt'
    $run = Start-Process -FilePath "$check\CheckSetup.exe" -WindowStyle Hidden -ArgumentList @('--report',('"' + $report + '"')) -PassThru -Wait
    if ($run.ExitCode) {throw 'Setup check failed.'}
    $result = Get-Content -LiteralPath $report -Raw
    foreach ($expected in '54/54 valid starter WAV','54/54 valid starter SP5','[OK] Built-in SP5 encoder','[Optional] FFmpeg unavailable','[OK] Editor, interface files') {
        if (!$result.Contains($expected)) {throw "Unexpected setup report. See $report"}
    }
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    & $csc /nologo /target:exe /platform:x86 /codepage:65001 "/out:$check\SmokeTests.exe" tests\SmokeTests.cs Project.cs Audio.cs "/r:$check\DroidPub.Sp5.dll" "/r:$check\DroidPub.Programmer.dll" /r:System.Web.Extensions.dll
    if ($LASTEXITCODE) {throw 'Cannot compile offline verification.'}
    & "$check\SmokeTests.exe"
    if ($LASTEXITCODE) {throw 'Starter builds failed offline.'}
    Copy-Item -LiteralPath tests\ui-check.js -Destination $check
    $probe = Join-Path $work 'probe'
    New-Item -ItemType Directory -Path $probe | Out-Null
    $run=Start-Process -FilePath "$check\$app.exe" -ArgumentList @('--ui-check',('"' + $probe + '"')) -WindowStyle Hidden -PassThru -Wait
    if ($run.ExitCode -or !(Test-Path "$probe\program.png")) {throw "UI tests failed. See $probe"}
    Copy-Item -LiteralPath $archive -Destination $release -Force
    if ((Get-FileHash $archive).Hash -ne (Get-FileHash $release).Hash) {throw 'Distribution copy failed.'}
    Write-Host "Verified $release"
    Write-Host "Check results in $work"
} finally {
    $env:DROIDPUB_OFFLINE_TEST = $previousMode
    Pop-Location
}
