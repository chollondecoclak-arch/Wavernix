param([switch]$Tests,[switch]$UnitTests,[switch]$Benchmark,[switch]$WebSetup)
$ErrorActionPreference='Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\..\..")
$build = "$PSScriptRoot\obj"
$dist = "$root\dist\Windows"
foreach ($path in "$root\dist",$dist,$build) {
    if ([IO.Directory]::Exists($path) -and ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected directory link'
    }
    [void][IO.Directory]::CreateDirectory($path)
}
$framework="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$compiler="$framework\csc.exe"
$flags=@('/nologo','/noconfig','/nostdlib+','/platform:x64','/optimize+','/codepage:65001','/utf8output','/warn:4')
$flags+=@("/resource:$PSScriptRoot\en.lang,Wavernix.en.lang","/resource:$PSScriptRoot\ru.lang,Wavernix.ru.lang")
$flags+=@("/resource:$PSScriptRoot\Main.xaml,Wavernix.Main.xaml","/win32icon:$PSScriptRoot\Wavernix.ico","/win32manifest:$PSScriptRoot\Wavernix.manifest")
foreach ($ref in 'mscorlib','System','System.Core','System.Xml','System.Runtime.Serialization','System.Security','System.Xaml','System.ServiceProcess','WPF\WindowsBase','WPF\PresentationFramework','WPF\PresentationCore') {
    $flags += "/reference:$framework\$ref.dll"
}
$sources = @("$PSScriptRoot\Updates.cs","$PSScriptRoot\Lang.cs","$PSScriptRoot\Program.cs","$PSScriptRoot\Effects.cs","$PSScriptRoot\UiCheck.cs","$PSScriptRoot\Profiles.cs","$PSScriptRoot\Tunnel.cs","$PSScriptRoot\LinkCheck.cs","$PSScriptRoot\Themes.cs")
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    $env:TEMP=$env:TMP=$build
    if ($WebSetup) {
        if ($Tests -or $UnitTests -or $Benchmark) { throw 'Use -WebSetup separately. This mode includes offline installer tests.' }
        # Wrap the existing client byte for byte. Never read or package anything beside it.
        $client="$dist\Wavernix.exe"
        $web="$build\WebSetup"
        foreach ($path in $client,$web) {
            if ([IO.File]::Exists($path) -or [IO.Directory]::Exists($path)) {
                if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {throw 'Unexpected link'}
            }
        }
        if ([Reflection.AssemblyName]::GetAssemblyName($client).Version -ne [version]'1.1.0.0' -or
            [Diagnostics.FileVersionInfo]::GetVersionInfo($client).ProductName -ne 'Wavernix') {throw 'Build Wavernix 1.1.0 first'}
        [void][IO.Directory]::CreateDirectory($web)
        $env:TEMP=$env:TMP=$web
        $name='Wavernix-1.1.0-WebSetup-x64.exe'
        [IO.File]::WriteAllText("$web\digest.txt",(Get-FileHash -LiteralPath $client -Algorithm SHA256).Hash)
        $webFlags=$flags | Where-Object { $_ -notmatch 'Main.xaml' }
        $webSources=@("$PSScriptRoot\Lang.cs","$PSScriptRoot\Setup.cs","$PSScriptRoot\WebSetup.cs")
        & $compiler @webFlags '/target:winexe' '/define:SETUP;WEB_SETUP' "/out:$web\$name" "/resource:$client,Payload" "/resource:$web\digest.txt,Digest" @webSources
        if ($LASTEXITCODE) {throw 'Web setup compilation failed'}
        & $compiler @webFlags '/target:exe' "/out:$web\WebSetupTests.exe" @webSources "$PSScriptRoot\WebSetupTests.cs"
        if ($LASTEXITCODE) {throw 'Web setup test compilation failed'}
        & "$web\WebSetupTests.exe" "$web\$name" $client
        if ($LASTEXITCODE) {throw 'Offline web setup tests failed'}
        $dest="$root\dist\$name"
        if ([IO.File]::Exists($dest) -and ([IO.File]::GetAttributes($dest) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected installer link'
        }
        [IO.File]::Copy("$web\$name",$dest,$true)
        Write-Output "Built $dest"
        return
    }
    $iconFlags=$flags | Where-Object { $_ -notmatch '^/(resource|win32icon|win32manifest):' }
    & $compiler @iconFlags '/target:exe' "/out:$build\IconBuilder.exe" "$PSScriptRoot\Lang.cs" "$PSScriptRoot\Artwork.cs" "$PSScriptRoot\Winter.cs" "$PSScriptRoot\Themes.cs" "$PSScriptRoot\IconBuilder.cs"
    if ($LASTEXITCODE) { throw 'Icon compilation failed.' }
    & "$build\IconBuilder.exe" "$PSScriptRoot\Wavernix.ico" $build
    if ($LASTEXITCODE) { throw 'Icon generation failed.' }
    # Only the named UI assets are embedded. Do not glob the output directory.
    $setupFlags=$flags | Where-Object { $_ -notmatch 'Main.xaml' }
    $assets=foreach ($skin in 'Dark','Ocean','Light','Iris','Ice') { "$skin.world"; "$skin.mark"; "$skin.festive" }
    $assets+=foreach ($row in 0,1) { foreach ($part in 0,1,2) { "Winter$row.$part" } }
    foreach ($asset in $assets) { $flags+="/resource:$build\$asset.png,Wavernix.Art.$asset" }
    if ($Benchmark) {
        & $compiler @flags '/target:exe' '/main:Wavernix.Benchmark' "/out:$build\Benchmark.exe" @sources "$PSScriptRoot\Benchmark.cs"
        if ($LASTEXITCODE) { throw 'Benchmark compilation failed.' }
        foreach ($n in 1..5) {
            & "$build\Benchmark.exe"
            if ($LASTEXITCODE) { throw 'Benchmark failed.' }
        }
        if (!$Tests -and !$UnitTests) { return }
    }
    & $compiler @flags '/target:winexe' "/out:$build\Wavernix.exe" @sources
    if ($LASTEXITCODE) { throw 'Application compilation failed.' }
    Write-Output "Built $build\Wavernix.exe"
    $setup="Wavernix-1.1.0-Setup-x64.exe"
    [IO.File]::WriteAllText("$build\digest.txt",(Get-FileHash -LiteralPath "$build\Wavernix.exe" -Algorithm SHA256).Hash)
    & $compiler @setupFlags '/target:winexe' '/define:SETUP' "/out:$build\$setup" "/resource:$build\Wavernix.exe,Payload" "/resource:$build\digest.txt,Digest" "$PSScriptRoot\Lang.cs" "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE) {throw 'Setup build failed'}
    if ($Tests) {
        $check = [Diagnostics.ProcessStartInfo]::new("$build\Wavernix.exe",'--check-ui')
        $check.WorkingDirectory=$build
        $check.UseShellExecute=$false
        $check.CreateNoWindow=$true
        $check.RedirectStandardOutput=$true
        $process=[Diagnostics.Process]::Start($check)
        $pngs=[IO.MemoryStream]::new()
        try {
            $read=$process.StandardOutput.BaseStream.CopyToAsync($pngs)
            if (!$process.WaitForExit(45000)) {
                $process.Kill()
                throw 'Wavernix UI check timed out'
            }
            [void]$read.GetAwaiter().GetResult()
            if ($process.ExitCode -ne 0) { throw "Wavernix UI check failed ($($process.ExitCode))" }
            $pngs.Position=0
            $reader=[IO.BinaryReader]::new($pngs)
            foreach ($theme in 'mint','graphite','sapphire','amethyst','ice') {
                foreach ($page in 'home','profile','configs','settings','standard','standard-settings','standard-profile','standard-configs') {
                    $length=$reader.ReadInt32()
                    if ($length -lt 5000 -or $length -gt $pngs.Length-$pngs.Position) { throw "Invalid frame $theme-$page ($length)" }
                    [IO.File]::WriteAllBytes("$build\$theme-$page.png",$reader.ReadBytes($length))
                }
            }
            if ($pngs.Position -ne $pngs.Length) { throw 'Unexpected frame count' }
        } finally { $pngs.Dispose(); $process.Dispose() }
        Write-Output 'Wavernix.exe --check-ui: 5 themes x 4 pages x 2 seasonal modes OK (offline, no vault or tunnel)'
    }
    if ($Tests -or $UnitTests) {
        & $compiler @flags '/define:OFFLINE_TESTS' '/target:exe' '/main:Wavernix.Tests' "/out:$build\Tests.exe" @sources "$PSScriptRoot\Setup.cs" "$PSScriptRoot\Tests.cs"
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        $testArgs=@($build)
        if ($Tests) { $testArgs+='--release-frames' }
        & "$build\Tests.exe" @testArgs
        if ($LASTEXITCODE) { throw 'Offline tests failed.' }
    }
    if ($Tests -or !$UnitTests) {
        $target="$dist\Wavernix.exe"
        try {
            [IO.File]::Copy("$build\Wavernix.exe",$target,$true)
        } catch [IO.IOException] {
            if (($_.Exception.HResult -band 65535) -notin 32,33,1224) { throw }
            $target="$dist\Wavernix-1.1.0.exe"
            [IO.File]::Copy("$build\Wavernix.exe",$target,$true)
            Write-Warning 'Wavernix.exe was busy. Wrote the new version alongside it.'
        }
        [IO.File]::Copy("$build\$setup","$root\dist\$setup",$true)
        Write-Output "Published $target"
        if ($Tests) {
            # Only these two files belong in a release, never the vault beside the EXE.
            $package="$root\dist\Wavernix-1.1.0-Windows-x64.zip"
            $file=[IO.File]::Create($package)
            try {
                $zip=[IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create)
                try {
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$build\Wavernix.exe",'Wavernix.exe')
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$PSScriptRoot\Wavernix.txt",'Wavernix.txt')
                } finally { $zip.Dispose() }
            } finally { $file.Dispose() }
            Write-Output "Packaged $package"
            $preview="$root\dist\Preview"
            if ([IO.Directory]::Exists($preview) -and ([IO.File]::GetAttributes($preview) -band [IO.FileAttributes]::ReparsePoint)) {
                throw 'Unexpected preview directory link'
            }
            [void][IO.Directory]::CreateDirectory($preview)
            foreach ($page in 'Settings','Profile','Editor','Home') {
                foreach ($size in 'en-','en-small-') {
                    [IO.File]::Copy("$build\$size$page.png","$preview\$size$page.png",$true)
                }
            }
            foreach ($logo in 'Wavernix','Wavernix-winter') {
                [IO.File]::Copy("$build\$logo.png","$preview\$logo.png",$true)
            }
            foreach ($theme in 'mint','graphite','sapphire','amethyst','ice') {
                foreach ($page in 'home','profile','configs','settings','standard','standard-settings','standard-profile','standard-configs','overview') {
                    [IO.File]::Copy("$build\$theme-$page.png","$preview\$theme-$page.png",$true)
                }
            }
        }
    }
} finally { $env:TEMP=$oldTemp; $env:TMP=$oldTmp }
