# Builds WowVault.exe from source.
#   powershell -ExecutionPolicy Bypass -File build.ps1            -> WowVault.exe
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Release   -> also dist\WowVault-<version>.zip + SHA-256
#
# Needs only Windows (the C# compiler of .NET Framework 4.x is part of Windows).
# The Microsoft WebView2 SDK DLLs are downloaded from NuGet on the first build (pinned version, checksum verified)
# and embedded into the exe together with ui\*; the app unpacks them at runtime.
param([switch]$Release)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$WebView2Version = '1.0.4370.26'
$WebView2Sha256  = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
$libFiles = @{
  'Microsoft.Web.WebView2.Core.dll'     = 'lib/net462/Microsoft.Web.WebView2.Core.dll'
  'Microsoft.Web.WebView2.WinForms.dll' = 'lib/net462/Microsoft.Web.WebView2.WinForms.dll'
  'WebView2Loader.dll'                  = 'runtimes/win-x64/native/WebView2Loader.dll'
}

# ---- WebView2 SDK
$missing = @($libFiles.Keys | Where-Object { -not (Test-Path "lib\$_") })
if ($missing.Count -gt 0) {
  Write-Host "Downloading Microsoft.Web.WebView2 $WebView2Version from nuget.org..."
  New-Item -ItemType Directory -Force lib | Out-Null
  $pkg = Join-Path $env:TEMP "Microsoft.Web.WebView2.$WebView2Version.nupkg"
  Invoke-WebRequest -UseBasicParsing "https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2/$WebView2Version" -OutFile $pkg
  $hash = (Get-FileHash $pkg -Algorithm SHA256).Hash
  if ($hash -ne $WebView2Sha256) { Remove-Item $pkg; throw "WebView2 package checksum mismatch: $hash" }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $zip = [IO.Compression.ZipFile]::OpenRead($pkg)
  try {
    foreach ($name in $libFiles.Keys) {
      $entry = $zip.GetEntry($libFiles[$name])
      [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $PSScriptRoot "lib\$name"), $true)
    }
  } finally { $zip.Dispose(); Remove-Item $pkg }
}

# ---- compile
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = @(
  '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
  '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:System.Web.Extensions.dll',
  '/r:lib\Microsoft.Web.WebView2.Core.dll', '/r:lib\Microsoft.Web.WebView2.WinForms.dll'
)
$res = @()
foreach ($name in $libFiles.Keys) { $res += "/resource:lib\$name,lib/$name" }
foreach ($f in Get-ChildItem ui -File) { $res += "/resource:ui\$($f.Name),ui/$($f.Name)" }

& $csc /nologo /target:winexe /optimize+ /platform:x64 /win32icon:WowVault.ico @refs @res /out:WowVault.exe WowVault.cs WebWindow.cs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built WowVault.exe"

# ---- release package
if ($Release) {
  $version = [regex]::Match((Get-Content WowVault.cs -Raw), 'Version = "([^"]+)"').Groups[1].Value
  New-Item -ItemType Directory -Force dist | Out-Null
  $stage = Join-Path $env:TEMP "WowVault-release"
  if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
  New-Item -ItemType Directory $stage | Out-Null
  Copy-Item WowVault.exe, LICENSE, THIRD-PARTY-NOTICES.md $stage
  Copy-Item README.md (Join-Path $stage 'README.md')
  $zipPath = "dist\WowVault-$version.zip"
  if (Test-Path $zipPath) { Remove-Item $zipPath }
  Compress-Archive -Path "$stage\*" -DestinationPath $zipPath
  Remove-Item -Recurse -Force $stage
  $lines = foreach ($f in @('WowVault.exe', $zipPath)) { "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLower(), (Split-Path -Leaf $f) }
  $lines | Set-Content "dist\SHA256SUMS.txt"
  Write-Host "Release files in dist\:"; $lines | ForEach-Object { Write-Host "  $_" }
}
