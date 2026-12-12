param([string]$ClientRoot,[string]$ServerRoot,[switch]$KeepScreenshots,[string]$MapProject)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$workspace=Split-Path -Parent $repo
if(!$ClientRoot){$ClientRoot=Join-Path $workspace 'TTBuild/runtime/client/Mu76573'}
if(!$ServerRoot){$ServerRoot=Join-Path $workspace 'TTBuild/runtime/server'}
$client=(Resolve-Path -LiteralPath $ClientRoot).Path
$server=(Resolve-Path -LiteralPath $ServerRoot).Path
$vs=& (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe') -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
$compiler=Join-Path $vs 'MSBuild/Current/Bin/Roslyn/csc.exe'
$refs=Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$libraries=foreach($a in 'mscorlib','System','System.Core','System.Drawing','System.Xml','System.Windows.Forms','System.Numerics'){
    '/reference:' + (Join-Path $refs ($a+'.dll'))
}
$leaf='TitanDataStudio-ui-'+[Guid]::NewGuid().ToString('N')
$tempRoot=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$folder=[IO.Directory]::CreateDirectory((Join-Path $tempRoot $leaf)).FullName
$exe=Join-Path $folder 'VerifyUI.exe'
$sources=(Get-ChildItem -LiteralPath $repo -Filter '*.cs' -File).FullName
try {
    Copy-Item -LiteralPath (Join-Path $repo 'AssetsNative/TitanModelCodec.dll') -Destination $folder
    Copy-Item -LiteralPath (Join-Path $repo 'Examples') -Destination $folder -Recurse
    if ($MapProject) { [IO.File]::WriteAllText((Join-Path $folder 'example.txt'),(Resolve-Path -LiteralPath $MapProject).Path) }
    & $compiler /nologo /noconfig /nostdlib+ /platform:x86 /langversion:7.3 /optimize+ /main:TitanDataStudio.VerifyUI "/out:$exe" $libraries $sources (Join-Path $PSScriptRoot 'VerifyUI.cs') (Join-Path $PSScriptRoot 'VerifyMapUI.cs')
    if($LASTEXITCODE){throw "Compiler exited with $LASTEXITCODE"}
    & $exe $client $server $folder
    if($LASTEXITCODE){throw "UI verification exited with $LASTEXITCODE"}
} catch {
    Write-Host "Test copies retained in $folder"
    throw
}
if($KeepScreenshots){Write-Host "Window captures retained in $folder"}
elseif((Resolve-Path -LiteralPath $folder).Path -eq [IO.Path]::GetFullPath((Join-Path $tempRoot $leaf)) -and $leaf -match '^TitanDataStudio-ui-[a-f0-9]{32}$'){
    Remove-Item -LiteralPath $folder -Recurse -Force
}
