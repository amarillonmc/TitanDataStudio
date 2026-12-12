param([switch]$KeepCopies)
# Offline integration with the existing GameServer/Tests/Test-CustomWorlds fixtures.
# They are linked against the normal and castle server objects and open no network or database.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$build=Join-Path (Split-Path -Parent $root) 'TTBuild'
$base=Join-Path $build 'runtime\server'
$leaf='TitanDataStudio-world-server-'+[Guid]::NewGuid().ToString('N')
$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$work=[IO.Directory]::CreateDirectory((Join-Path $temp $leaf)).FullName
$stage=Join-Path $work 'Package'
$server=Join-Path $stage 'Server'
try {
    $ini=Join-Path $work 'map.ini'
    $client=Join-Path $build 'runtime\client\Mu76573'
    [IO.File]::WriteAllText($ini,"ClientRoot=$client`nServerRoot=$base`n")
    & (Join-Path $root 'bin\Release\TitanDataStudio.exe') --map --config $ini export (Join-Path $root 'Examples\Windbell\Windbell.ttworld') $stage | Out-Host
    if($LASTEXITCODE){throw 'Map export failed.'}
    $gs=[IO.Directory]::CreateDirectory((Join-Path $server 'GameServer')).FullName
    foreach($rel in 'Data\MapServerInfo.dat','Data\Monsters\Monster.txt','SCFData\SCFBots\SCF_BotWarper.txt'){
        $dest=Join-Path $server $rel
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $dest))
        if(!(Test-Path -LiteralPath $dest)){Copy-Item -LiteralPath (Join-Path $base $rel) -Destination $dest}
    }
    foreach($att in Get-ChildItem -LiteralPath (Join-Path $base 'Data\Terrains') -File -Filter '*.att'){
        $dest=Join-Path $server ('Data\Terrains\'+$att.Name)
        if(!(Test-Path -LiteralPath $dest)){Copy-Item -LiteralPath $att.FullName -Destination $dest}
    }
    foreach($variant in 'Normal','Castle'){
        $fixture=Join-Path $build "work\gs\custom-worlds\$variant\worlds.exe"
        if(!(Test-Path -LiteralPath $fixture)){throw "Run GameServer\Tests\Test-CustomWorlds.ps1 first to build $fixture."}
        Push-Location -LiteralPath $work
        try {
            $lines=& $fixture $gs 1
            $lines | Write-Output
            if($LASTEXITCODE){throw "$variant world fixture failed ($LASTEXITCODE)."}
            if($lines -notcontains 'Checked 64 portal links.'){throw "$variant did not find the two additional portals."}
            if($variant -eq 'Normal' -and $lines -notcontains 'Checked M moves to 19 worlds.'){throw 'New M entry missing.'}
        } finally {Pop-Location}
    }
} catch {
    Write-Host "Test files retained in $work"
    throw
}
if($KeepCopies){Write-Host "Test copies retained in $work"}
elseif((Resolve-Path -LiteralPath $work).Path -eq [IO.Path]::GetFullPath((Join-Path $temp $leaf)) -and $leaf -match '^TitanDataStudio-world-server-[a-f0-9]{32}$'){
    Remove-Item -LiteralPath $work -Recurse -Force
}
