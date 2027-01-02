$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $root "G+ Ghost Clicker.exe"
$ico = Join-Path $root "assets\logo.ico"
$png = Join-Path $root "assets\logo.png"

$sources = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/out:$out",
    "/win32icon:$ico",
    "/resource:$png,GhostClick.logo.png",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$fx\System.Xaml.dll",
    "/r:$fx\System.Web.Extensions.dll",
    "/r:$fx\System.Core.dll",
    "/r:$fx\System.dll"
) + $sources

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Host "Built $out"
