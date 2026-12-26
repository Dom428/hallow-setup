# Builds HallowSetup.exe with the C# compiler that ships with Windows (.NET Framework 4.8) - nothing to install.
#   .\build.ps1 -Tests   also tests\SetupTests.exe (unit tests: light / dark mode, contrast, the theme colours)
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'HallowSetup.exe'
$refs = "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$wpf\UIAutomationProvider.dll", "$wpf\UIAutomationTypes.dll", "$fw\System.Xaml.dll",
    "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\System.Core.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Xml.dll", "$fw\System.Runtime.dll"
$args = @('/nologo', '/target:winexe', '/optimize+', "/out:$out", "/win32icon:$src\hallow.ico", "/resource:$src\Theme.xaml,HallowSetup.Theme.xaml") +
    (Get-ChildItem "$src\icons" -Filter *.png | ForEach-Object { "/resource:$($_.FullName),HallowSetup.icon.$($_.Name)" }) +
    ($refs | ForEach-Object { "/reference:$_" }) + (Get-ChildItem $src -Filter *.cs | ForEach-Object FullName)
& "$fw\csc.exe" @args
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $out ($([math]::Round((Get-Item $out).Length / 1KB)) KB)"
if ($Tests) {
    $t = Join-Path $PSScriptRoot 'tests\SetupTests.exe'
    $targs = @('/nologo', '/target:exe', '/optimize+', "/out:$t", '/main:HallowSetup.Tests.Run') + ($refs | ForEach-Object { "/reference:$_" }) +
        (Get-ChildItem $src -Filter *.cs | ForEach-Object FullName) + (Get-ChildItem (Join-Path $PSScriptRoot 'tests') -Filter *.cs | ForEach-Object FullName)
    & "$fw\csc.exe" @targs
    if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
    "Built $t"
}
