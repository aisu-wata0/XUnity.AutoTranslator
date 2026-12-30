$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $solution = 'XUnity.AutoTranslator.sln'
    # Packaging targets use tools/xzip.exe. Skip rebuilding that unrelated utility.
    $filtered = 'AIsu.Release.sln'
    if (Test-Path $filtered) { throw "Temporary solution $filtered already exists" }
    try {
        Get-Content $solution | Where-Object {
            $_ -notmatch '70A12896-52AF-444C-99EE-7D8E779741CA\}\.Release\|Any CPU\.Build\.0'
        } | Set-Content $filtered -Encoding utf8
        & msbuild $filtered /restore /p:Configuration=Release /p:GeneratePackageOnBuild=false "/p:PathMap=$PSScriptRoot=/_/XUnity" /verbosity:quiet /nologo
        if ($LASTEXITCODE) { throw 'Release build failed' }
    } finally {
        Remove-Item -LiteralPath $filtered -ErrorAction SilentlyContinue
    }
    $expected = @('BepInEx','BepInEx-IL2CPP','Developer','Developer-IL2CPP','IPA','MelonMod','MelonMod-IL2CPP','ReiPatcher','UnityInjector') | ForEach-Object { "XUnity.AutoTranslator-$_-5.6.4.zip" }
    $expected += @('XUnity.ResourceRedirector-BepInEx-2.1.0.zip','XUnity.ResourceRedirector-BepInEx-IL2CPP-2.1.0.zip')
    function Assert-ReleaseBytes($bytes, $path) {
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$bytes))
        if ($hash -ne (Get-FileHash -LiteralPath $path).Hash) { throw "Package mismatch for $path" }
    }
    $core = 'XUnity.AutoTranslator.Plugin.Core.dll'
    $checksums = foreach ($name in $expected) {
        $file = Get-Item "dist/$name"
        $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        $target = if ($name -match 'IL2CPP') { 'net6.0' } else { 'net35' }
        $path = "src/XUnity.AutoTranslator.Plugin.Core/bin/Release/$target/$core"
        $found = 0
        try {
            foreach ($entry in $zip.Entries) {
                if ($entry.FullName -match '(^[\\/]|(^|[\\/])\.\.([\\/]|$)|\.env$|\.sqlite$|\.ini$)') { throw "Unexpected entry $entry" }
                $stream = $entry.Open()
                $memory = [IO.MemoryStream]::new()
                try { $stream.CopyTo($memory); $bytes = $memory.ToArray() }
                finally { $stream.Dispose(); $memory.Dispose() }
                if ($entry.Name -eq $core) { Assert-ReleaseBytes $bytes $path; $found++ }
                if ($entry.Name -eq 'SetupReiPatcherAndAutoTranslator.exe') {
                    $assembly = [Reflection.Assembly]::Load($bytes)
                    $reader = [Resources.ResourceReader]::new($assembly.GetManifestResourceStream('XUnity.AutoTranslator.Setup.Properties.Resources.resources'))
                    try {
                        $resources = @{}
                        foreach ($item in $reader) { $resources[$item.Key] = $item.Value }
                        Assert-ReleaseBytes $resources['XUnity_AutoTranslator_Plugin_Core'] $path
                        Assert-ReleaseBytes $resources['ReiPatcher'] 'libs/ReiPatcher.exe'
                        $found++
                    } finally { $reader.Dispose() }
                }
                if ($name -like 'XUnity.ResourceRedirector-*' -and $entry.Name -eq 'XUnity.ResourceRedirector.dll') {
                    Assert-ReleaseBytes $bytes "src/XUnity.ResourceRedirector/bin/Release/$target/XUnity.ResourceRedirector.dll"
                    $found++
                }
            }
        } finally { $zip.Dispose() }
        if ($found -ne 1) { throw "Missing or duplicate payload in $name" }
        $asset = $name.Replace('-5.6.4.zip','-5.6.4.aisu.1.1.zip').Replace('-2.1.0.zip','-2.1.0-5.6.4.aisu.1.1.zip')
        $dest = Join-Path $file.DirectoryName $asset
        Copy-Item -LiteralPath $file.FullName -Destination $dest
        if ($name -like '*ReiPatcher*') {
            $archive = [IO.Compression.ZipFile]::Open($dest,'Update')
            try {
                $old = $archive.Entries | Where-Object Name -eq 'SetupReiPatcherAndAutoTranslator.exe'
                $new = $archive.CreateEntry('SetupReiPatcherAndAutoTranslator-5.6.4.aisu.1.1.exe')
                $inputStream = $old.Open()
                $outputStream = $new.Open()
                try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose(); $inputStream.Dispose() }
                $old.Delete()
            } finally { $archive.Dispose() }
        }
        (Get-FileHash $dest).Hash.ToLowerInvariant() + '  ' + $asset
    }
    $checksums | Set-Content dist/SHA256SUMS.txt -Encoding ascii
} finally { Pop-Location }
