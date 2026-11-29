# Run from an x86 Native Tools Command Prompt for Visual Studio 2022.
# Supply the extracted Crypto++ 8.9.0 source directory.
param([Parameter(Mandatory=$true)][string]$CryptoSource)
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path -LiteralPath $CryptoSource).Path
$project = Join-Path $src 'cryptlib.vcxproj'
& msbuild $project /p:Configuration=Release /p:Platform=Win32 /p:PlatformToolset=v143 /p:WindowsTargetPlatformVersion=10.0 /v:minimal
if ($LASTEXITCODE) { throw 'Crypto++ build failed.' }
$lib = Get-ChildItem -LiteralPath $src -Recurse -Filter cryptlib.lib | Where-Object { $_.FullName -match 'Release' -and $_.FullName -notmatch 'x64' } | Select-Object -First 1
if (!$lib) { throw 'Win32 Release cryptlib.lib is missing.' }
$scratch = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('TitanCodec-' + [Guid]::NewGuid()))).FullName
Push-Location $scratch
try {
    & cl /nologo /EHsc /O2 /MT /LD "/I$src" (Join-Path $PSScriptRoot 'Decoder.cpp') $lib.FullName /link /OPT:REF /OPT:ICF /Brepro '/OUT:TitanModelCodec.dll'
    if ($LASTEXITCODE) { throw 'BMD decoder build failed.' }
    Copy-Item -LiteralPath 'TitanModelCodec.dll' -Destination $PSScriptRoot -Force
} finally { Pop-Location }
