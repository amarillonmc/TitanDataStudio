param(
    [string] $ClientRoot,
    [string] $ServerRoot
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$workspace = Split-Path -Parent $repo
if (!$ClientRoot) { $ClientRoot = Join-Path $workspace 'TTBuild\runtime\client\Mu76573' }
if (!$ServerRoot) { $ServerRoot = Join-Path $workspace 'TTBuild\runtime\server' }
$client = (Resolve-Path -LiteralPath $ClientRoot).Path
$server = (Resolve-Path -LiteralPath $ServerRoot).Path
$locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $locator -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with MSBuild and the .NET Framework 4.8 targeting pack.' }
$compiler = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$reference = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$libraries = foreach ($assembly in 'mscorlib','System','System.Core','System.Xml','System.Drawing','System.Windows.Forms') {
    '/reference:' + (Join-Path $reference ($assembly + '.dll'))
}
$sources = foreach ($file in 'UiText','Core','Tables','TablesSchema','TablesNames','LocalText','ServerTables','ServerSchema','AddOptionClient','Work','SetMembership','FileBatch','TooltipForm') {
    Join-Path $repo ($file + '.cs')
}
$sources += Join-Path $PSScriptRoot 'VerifyTooltip.cs'
$scratch = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$leaf = 'TitanDataStudio-verify-' + [Guid]::NewGuid().ToString('N')
$testDir = [IO.Directory]::CreateDirectory((Join-Path $scratch $leaf)).FullName
$exe = Join-Path $testDir 'Verify.exe'
try {
    & $compiler /nologo /noconfig /nostdlib+ /langversion:7.3 /platform:x86 /target:exe /main:TitanDataStudio.Verify "/out:$exe" $libraries $sources (Join-Path $PSScriptRoot 'Verify.cs')
    if ($LASTEXITCODE) { throw "Compiler exited with $LASTEXITCODE" }
    & $exe $client $server $testDir (Join-Path $repo 'TitanDataStudio.ini')
    if ($LASTEXITCODE) { throw "Verification exited with $LASTEXITCODE" }
} catch {
    Write-Host "Test copies retained in $testDir"
    throw
}
$verified = (Resolve-Path -LiteralPath $testDir).Path
if ([IO.Path]::GetFullPath($verified) -eq [IO.Path]::GetFullPath((Join-Path $scratch $leaf)) -and
    $leaf -match '^TitanDataStudio-verify-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $verified -Recurse -Force
}
