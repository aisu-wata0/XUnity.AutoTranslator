param([switch]$SkipRestore)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $compiler = & $vswhere -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    if (!$compiler) { throw 'Install Visual Studio Build Tools with Roslyn and MSBuild.' }
    $msbuild = Join-Path (Split-Path (Split-Path $compiler)) 'MSBuild.exe'
    $sdk = dotnet --list-sdks | Where-Object { $_ -match '^6\.0\.\d+ ' } | Select-Object -Last 1
    if ($sdk -notmatch '^(\S+) \[(.+)\]') { throw 'Install .NET SDK 6.0.' }
    $oldSdk = $env:MSBuildSDKsPath
    $oldResolver = $env:MSBuildEnableWorkloadResolver
    try {
        $env:MSBuildSDKsPath = Join-Path $Matches[2] "$($Matches[1])\Sdks"
        $env:MSBuildEnableWorkloadResolver = 'false'
        $project = 'src\XUnity.AutoTranslator.Plugin.Core'
        $flags = @('/nologo','/v:minimal','/p:Configuration=AIsu','/p:Optimize=true','/p:GeneratePackageOnBuild=false')
        if (!$SkipRestore) { $flags += '/restore' }
        & $msbuild "$project\XUnity.AutoTranslator.Plugin.Core.csproj" @flags
        if ($LASTEXITCODE) { throw 'Core build failed.' }
        & $msbuild "test\AIsu\Smoke.csproj" @flags
        if ($LASTEXITCODE) { throw 'IL2CPP transport test compilation failed.' }
    } finally {
        $env:MSBuildSDKsPath = $oldSdk
        $env:MSBuildEnableWorkloadResolver = $oldResolver
    }
    $dll = 'XUnity.AutoTranslator.Plugin.Core.dll'
    foreach ($target in @('net35','net6.0')) {
        $runtime = if ($target -eq 'net35') { 'Mono' } else { 'IL2CPP' }
        $dest = New-Item -Force -ItemType Directory "dist\AIsu\$runtime"
        Copy-Item -LiteralPath "$project\bin\AIsu\$target\$dll" -Destination $dest.FullName
    }
    Copy-Item -LiteralPath LICENSE -Destination 'dist\AIsu\LICENSE'
    & $compiler /nologo /reference:libs\ExIni.dll "/reference:$project\bin\AIsu\net35\$dll" "/out:$project\bin\AIsu\net35\Smoke.exe" test\AIsu\Smoke.cs
    if ($LASTEXITCODE) { throw 'Smoke test compilation failed.' }
} finally {
    Pop-Location
}
