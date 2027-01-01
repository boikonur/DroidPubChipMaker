# Run from any directory. Use -Test for offline tests, -UiCheck for WebView2 checks.
[CmdletBinding()]
param([switch]$Test,[switch]$UiCheck,[switch]$Examples,[string]$Fixtures,[switch]$EncodeDemo,[switch]$LibrariesOnly)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $out = Join-Path $PSScriptRoot 'dist\DroidPub - Chip Maker'
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    if (!(Test-Path $csc)) { throw 'Install .NET Framework 4.8 with the x86 C# compiler.' }

    foreach ($dir in @('vendor','.build',$out,"$out\ui")) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    $opts = @('/nologo','/platform:x86','/optimize+','/codepage:65001','/warn:4')
    $codec = "$out\DroidPub.Sp5.dll"
    $programmer = "$out\DroidPub.Programmer.dll"
    & $csc @opts /target:library "/out:$codec" Sp5.cs ManagedSp5.cs
    if ($LASTEXITCODE) {throw 'SP5 library compilation failed.'}
    & $csc @opts /target:library "/out:$programmer" Programmer.cs WinUsbSpi.cs Rom.cs
    if ($LASTEXITCODE) {throw 'Programmer library compilation failed.'}
    if ($LibrariesOnly) {return}
    $null = Get-Command node.exe
    if (!(Test-Path 'vendor\WebView2Loader.dll')) {
        $version = '1.0.4402.50'
        $hash = 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B'
        $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
        $zip = '.build\WebView2.zip'
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip
        if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $hash) {throw 'WebView2 SDK digest mismatch.'}
        Expand-Archive -LiteralPath $zip -DestinationPath '.build\WebView2' -Force
        foreach ($file in @('LICENSE.txt','NOTICE.txt','lib\net462\Microsoft.Web.WebView2.Core.dll','lib\net462\Microsoft.Web.WebView2.WinForms.dll','runtimes\win-x86\native\WebView2Loader.dll')) {
            Copy-Item -LiteralPath ".build\WebView2\$file" -Destination vendor
        }
    }
    foreach ($file in @('LICENSE.txt','NOTICE.txt','WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')) {
        Copy-Item -LiteralPath "vendor\$file" -Destination $out
    }
    foreach ($file in Get-ChildItem ui -Filter '*.js') {
        & node.exe --check $file.FullName
        if ($LASTEXITCODE) {throw "Invalid JavaScript in $file"}
    }
    Copy-Item ui\* -Destination "$out\ui"
    $sources = @('Project.cs','Audio.cs',"/r:$codec","/r:$programmer",'/r:System.Web.Extensions.dll')
    $win = @('/target:winexe','/win32manifest:app.manifest','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        '/r:vendor\Microsoft.Web.WebView2.Core.dll','/r:vendor\Microsoft.Web.WebView2.WinForms.dll')
    if (Test-Path 'app.ico') {$win += '/win32icon:app.ico'}
    & $csc @opts /target:exe "/out:$out\ChipAudio.exe" AudioWorker.cs "/r:$codec"
    if ($LASTEXITCODE) { throw 'Audio worker compilation failed.' }
    $indexArgs = @('make-media.js',$out)
    if ($EncodeDemo) { $indexArgs += '--encode-demo' }
    & node.exe @indexArgs
    if ($LASTEXITCODE) { throw 'Cannot package audio.' }
    & $csc @opts /target:winexe /main:ChipMaker.SetupCheck /win32manifest:app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$out\CheckSetup.exe" SetupCheck.cs @sources
    if ($LASTEXITCODE) {throw 'Setup checker compilation failed.'}
    $exe = "$out\DroidPub - Chip Maker.exe"
    & $csc @opts @win "/out:$exe" Desktop.cs @sources
    if ($LASTEXITCODE) {throw 'Desktop compilation failed.'}
    Copy-Item -LiteralPath 'README.md','Start Here.html' -Destination $out
    if (Test-Path docs) {Copy-Item docs -Recurse -Destination $out -Force}
    if ($Examples) {
        $staging = Join-Path $PSScriptRoot ('.build\examples-'+[guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $staging | Out-Null
        Copy-Item $codec,$programmer $staging
        Copy-Item "$out\media" $staging -Recurse
        & $csc @opts /target:exe "/out:$staging\Examples.exe" tools\Examples.cs @sources
        if ($LASTEXITCODE) {throw 'Example generator compilation failed.'}
        & "$staging\Examples.exe" "$out\Examples"
        if ($LASTEXITCODE) {throw 'Example creation failed.'}
    }
    if ($Test) {
        $tests = Join-Path $PSScriptRoot ('.build\test-'+[guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tests -Force | Out-Null
        Copy-Item "$out\ChipAudio.exe",$codec,$programmer $tests -Force
        Copy-Item "$out\media" $tests -Recurse -Force
        foreach ($suite in @('SmokeTests','RomTests','Sp5Tests','ManagedSp5Tests','ProgrammerTests','PortableTests')) {
            & $csc @opts /target:exe "/out:$tests\$suite.exe" "tests\$suite.cs" @sources
            if ($LASTEXITCODE) {throw "$suite compilation failed."}
        }
        # Isolate test dialogs and the fake programmer. Never link the USB transport here.
        $session = Join-Path $tests 'session'
        New-Item -ItemType Directory -Path $session | Out-Null
        Copy-Item "$out\*.dll" $session -Exclude DroidPub.Programmer.dll
        $sessionSources = @('tests\SessionTests.cs','Desktop.cs','Project.cs','Audio.cs','Rom.cs',"/r:$codec",
            '/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
            '/r:vendor\Microsoft.Web.WebView2.Core.dll','/r:vendor\Microsoft.Web.WebView2.WinForms.dll')
        & $csc @opts /target:exe /main:ChipMaker.SessionTests "/out:$session\SessionTests.exe" @sessionSources
        if ($LASTEXITCODE) {throw 'Native session test compilation failed.'}
        & "$session\SessionTests.exe"
        if ($LASTEXITCODE) {throw 'Native session checks failed.'}
        & "$tests\SmokeTests.exe"
        if ($LASTEXITCODE) {throw 'Project checks failed.'}
        & "$tests\PortableTests.exe"
        if ($LASTEXITCODE) {throw 'Portable project checks failed.'}
        & "$tests\ManagedSp5Tests.exe" "$out\media"
        if ($LASTEXITCODE) {throw 'Built-in SP5 checks failed.'}
        & node.exe tools\geax\cli.js test
        if ($LASTEXITCODE) {throw 'Event stream checks failed.'}
        if (Test-Path 'media\sp5\23.sp5') {
            & "$tests\Sp5Tests.exe" "$out\media"
            if ($LASTEXITCODE) {throw 'SP5 checks failed.'}
        }
        if ($Fixtures) {
            & "$tests\RomTests.exe" "$Fixtures\bb8-groups" "$Fixtures\bb8-test.bin" "$out\media\sp5"
            if ($LASTEXITCODE) {throw 'ROM checks failed.'}
            & "$tests\ProgrammerTests.exe" "$Fixtures\bb8-test.bin"
            if ($LASTEXITCODE) {throw 'Programmer simulation failed.'}
        } else {
            & "$tests\ProgrammerTests.exe"
            if ($LASTEXITCODE) {throw 'Programmer simulation failed.'}
        }
    }
    if ($UiCheck) {
        $check = Join-Path $PSScriptRoot ('.build\ui-'+[guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $check | Out-Null
        Copy-Item "$out\*" -Destination $check -Recurse
        Copy-Item 'tests\ui-check.js' $check
        $proc=Start-Process -FilePath "$check\DroidPub - Chip Maker.exe" -ArgumentList @('--ui-check',('"' + $check + '"')) -WindowStyle Hidden -PassThru -Wait
        if (Test-Path "$check\ui-error.txt") {throw (Get-Content "$check\ui-error.txt" -Raw)}
        if ($proc.ExitCode -or !(Test-Path "$check\program.png")) {throw "UI check failed. See $check"}
        Write-Host "Editor screenshot at $check\editor.png"
    }
    Write-Host "Built $exe"
} finally { Pop-Location }
