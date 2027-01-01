param(
    [Parameter(Mandatory)]
    [string] $ArchivePath
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$outputDirectory = Join-Path $repo 'StatsPlus\bin\Release\net48'
$files = @('StatsPlus.dll', 'PluginsData/StatsPlus/rrre_track_id_map.json')
$ArchivePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ArchivePath)

foreach ($file in $files) {
    $path = Join-Path $outputDirectory $file
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing or empty package file: $path"
    }
}

# SimHub supplies the runtime libraries and SDK assemblies.
$zip = [System.IO.Compression.ZipFile]::Open($ArchivePath, 'Create')
try {
    foreach ($file in $files) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $outputDirectory $file), $file) | Out-Null
    }
} finally {
    $zip.Dispose()
}

$zip = [System.IO.Compression.ZipFile]::OpenRead($ArchivePath)
try {
    if ($zip.Entries.Count -ne $files.Count) {
        throw "Unexpected file count in $ArchivePath"
    }
    foreach ($file in $files) {
        $entry = $zip.GetEntry($file)
        if (!$entry -or $entry.Length -ne (Get-Item -LiteralPath (Join-Path $outputDirectory $file)).Length) {
            throw "Missing or incomplete $file in $ArchivePath"
        }
    }
} finally {
    $zip.Dispose()
}

$hash = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path -Leaf $ArchivePath)" | Set-Content -LiteralPath "$ArchivePath.sha256" -Encoding ascii
Write-Host "Verified StatsPlus.dll and the RaceRoom track map in $ArchivePath"
