# Builds WoW Vault from source.
#   powershell -ExecutionPolicy Bypass -File build.ps1            -> bin\WowVault.exe (+ the WebView2 DLLs next to it)
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Release   -> also dist\WowVault-<version>.zip + SHA256SUMS.txt
#
# Needs only Windows (the C# compiler of .NET Framework 4.x is part of Windows).
# The Microsoft WebView2 SDK DLLs are downloaded from NuGet on the first build (pinned version, checksum verified)
# and shipped next to the exe. The UI files (ui\*) are embedded in the exe and served from memory.
param([switch]$Release)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$WebView2Version = '1.0.4370.26'
$WebView2Sha256  = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
$libFiles = [ordered]@{
  'Microsoft.Web.WebView2.Core.dll'     = 'lib/net462/Microsoft.Web.WebView2.Core.dll'
  'Microsoft.Web.WebView2.WinForms.dll' = 'lib/net462/Microsoft.Web.WebView2.WinForms.dll'
  'WebView2Loader.dll'                  = 'runtimes/win-x64/native/WebView2Loader.dll'
}

# ---- version must match in the code, the assembly info and the manifest
$src = Get-Content WowVault.cs -Raw
$version = [regex]::Match($src, 'const string Version = "([^"]+)"').Groups[1].Value
$asmVersion = [regex]::Match($src, 'AssemblyFileVersion\("([^"]+)"\)').Groups[1].Value
$manVersion = [regex]::Match((Get-Content WowVault.manifest -Raw), 'assemblyIdentity version="([^"]+)"').Groups[1].Value
if ("$version.0" -ne $asmVersion -or "$version.0" -ne $manVersion) {
  throw "Version mismatch: Program.Version=$version, AssemblyFileVersion=$asmVersion, manifest=$manVersion"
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

# ---- compile into bin\
New-Item -ItemType Directory -Force bin | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = @(
  '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
  '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:System.Web.Extensions.dll',
  '/r:lib\Microsoft.Web.WebView2.Core.dll', '/r:lib\Microsoft.Web.WebView2.WinForms.dll'
)
$res = @()
foreach ($f in Get-ChildItem ui -File) { $res += "/resource:ui\$($f.Name),ui/$($f.Name)" }

& $csc /nologo /target:winexe /optimize+ /platform:x64 /win32icon:WowVault.ico /win32manifest:WowVault.manifest `
  @refs @res /out:bin\WowVault.exe @(Get-ChildItem *.cs -File | ForEach-Object Name)
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
foreach ($name in $libFiles.Keys) { Copy-Item "lib\$name" "bin\$name" -Force }
Write-Host "Built bin\WowVault.exe $version"

# ---- release package
if ($Release) {
  New-Item -ItemType Directory -Force dist | Out-Null
  $stage = Join-Path $env:TEMP "WowVault-release"
  if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
  New-Item -ItemType Directory $stage | Out-Null
  Copy-Item bin\WowVault.exe, LICENSE, THIRD-PARTY-NOTICES.md, README.md $stage
  foreach ($name in $libFiles.Keys) { Copy-Item "bin\$name" $stage }
  $zipPath = "dist\WowVault-$version.zip"
  if (Test-Path $zipPath) { Remove-Item $zipPath }
  Compress-Archive -Path "$stage\*" -DestinationPath $zipPath
  Remove-Item -Recurse -Force $stage
  $lines = foreach ($f in @('bin\WowVault.exe', $zipPath)) { "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLower(), (Split-Path -Leaf $f) }
  $lines | Set-Content "dist\SHA256SUMS.txt"
  Write-Host "Release files in dist\:"; $lines | ForEach-Object { Write-Host "  $_" }
}
