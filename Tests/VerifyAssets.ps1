param([string]$ClientRoot, [switch]$AllModels, [switch]$KeepPreviews, [string]$MmdCharacter)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (!$ClientRoot) { $ClientRoot = Join-Path (Split-Path -Parent $repo) 'TTBuild/runtime/client/Mu76573' }
$client = (Resolve-Path -LiteralPath $ClientRoot).Path
$locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $locator -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with the .NET Framework 4.8 targeting pack.' }
$compiler = Join-Path $vs 'MSBuild/Current/Bin/Roslyn/csc.exe'
$refs = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$libraries = foreach ($a in 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Numerics') {
    '/reference:' + (Join-Path $refs ($a + '.dll'))
}
$sources = @((Get-ChildItem -LiteralPath $repo -Filter 'Assets*.cs' -File).FullName) + (Join-Path $repo 'UiText.cs')
$sources += Join-Path $PSScriptRoot 'VerifyMmd.cs'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$leaf = 'TitanDataStudio-assets-' + [Guid]::NewGuid().ToString('N')
$folder = [IO.Directory]::CreateDirectory((Join-Path $tempRoot $leaf)).FullName
$exe = Join-Path $folder 'VerifyAssets.exe'
try {
    Copy-Item -LiteralPath (Join-Path $repo 'AssetsNative/TitanModelCodec.dll') -Destination $folder
    & $compiler /nologo /noconfig /nostdlib+ /platform:x86 /langversion:7.3 /optimize+ "/out:$exe" $libraries $sources (Join-Path $PSScriptRoot 'VerifyAssets.cs')
    if ($LASTEXITCODE) { throw "Compiler exited with $LASTEXITCODE" }
    if ($MmdCharacter) { $MmdCharacter = (Resolve-Path -LiteralPath $MmdCharacter).Path }
    & $exe $client $folder ([int]$AllModels.IsPresent) $MmdCharacter
    if ($LASTEXITCODE) { throw "Asset verification exited with $LASTEXITCODE" }
} catch {
    Write-Host "Test copies retained in $folder"
    throw
}
if ($KeepPreviews) { Write-Host "Rendered PNGs and isolated import retained in $folder" }
elseif ((Resolve-Path -LiteralPath $folder).Path -eq [IO.Path]::GetFullPath((Join-Path $tempRoot $leaf)) -and
    $leaf -match '^TitanDataStudio-assets-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $folder -Recurse -Force
}
