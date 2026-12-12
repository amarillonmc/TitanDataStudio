param([string]$ClientRoot,[string]$ServerRoot,[switch]$KeepCopies)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$workspace = Split-Path -Parent $repo
if (!$ClientRoot) { $ClientRoot = Join-Path $workspace 'TTBuild/runtime/client/Mu76573' }
if (!$ServerRoot) { $ServerRoot = Join-Path $workspace 'TTBuild/runtime/server' }
$client = (Resolve-Path -LiteralPath $ClientRoot).Path
$server = (Resolve-Path -LiteralPath $ServerRoot).Path
$vs = & (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe') -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
$compiler = Join-Path $vs 'MSBuild/Current/Bin/Roslyn/csc.exe'
$refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$libraries = foreach ($a in 'mscorlib','System','System.Core','System.Drawing','System.Xml','System.Windows.Forms','System.Numerics') {
    '/reference:' + (Join-Path $refs ($a+'.dll'))
}
$leaf = 'TitanDataStudio-maps-' + [Guid]::NewGuid().ToString('N')
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$folder = [IO.Directory]::CreateDirectory((Join-Path $tempRoot $leaf)).FullName
$exe = Join-Path $folder 'VerifyMaps.exe'
$sources = (Get-ChildItem -LiteralPath $repo -Filter '*.cs' -File).FullName
try {
    Copy-Item -LiteralPath (Join-Path $repo 'AssetsNative/TitanModelCodec.dll') -Destination $folder
    & $compiler /nologo /noconfig /nostdlib+ /platform:x86 /langversion:7.3 /optimize+ /main:TitanDataStudio.VerifyMaps "/out:$exe" $libraries $sources (Join-Path $PSScriptRoot 'VerifyMaps.cs')
    if ($LASTEXITCODE) { throw "Compiler exited with $LASTEXITCODE" }
    & $exe $client $server $folder
    if ($LASTEXITCODE) { throw "Map verification exited with $LASTEXITCODE" }
} catch {
    Write-Host "Test copies retained in $folder"
    throw
}
if ($KeepCopies) { Write-Host "Test copies retained in $folder" }
elseif ((Resolve-Path -LiteralPath $folder).Path -eq [IO.Path]::GetFullPath((Join-Path $tempRoot $leaf)) -and $leaf -match '^TitanDataStudio-maps-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $folder -Recurse -Force
}
