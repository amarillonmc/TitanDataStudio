param([switch] $Package)
$ErrorActionPreference = 'Stop'
$locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$installation = & $locator -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (!$installation) { throw '需要 Visual Studio Build Tools 和 .NET Framework 4.8 targeting pack。' }
& (Join-Path $installation 'MSBuild\Current\Bin\MSBuild.exe') (Join-Path $PSScriptRoot TitanDataStudio.csproj) /nologo /v:minimal /p:Configuration=Release
if ($LASTEXITCODE) { exit $LASTEXITCODE }
if ($Package) {
    $release = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'release')).FullName
    $bin = Join-Path $PSScriptRoot 'bin\Release'
    $archive = Join-Path $release 'TitanDataStudio-win32.zip'
    $files = foreach ($file in 'TitanDataStudio.exe','TitanModelCodec.dll','CryptoPP-License.txt') {
        Join-Path $bin $file
    }
    # Package the source default, even when the developer has customized the working output INI.
    $files += Join-Path $PSScriptRoot 'TitanDataStudio.ini'
    Compress-Archive -LiteralPath $files -DestinationPath $archive -CompressionLevel Optimal -Force
    Get-Item -LiteralPath $archive | Select-Object FullName,Length
}
