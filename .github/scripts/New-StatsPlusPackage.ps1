param(
    [Parameter(Mandatory)]
    [string] $ArchivePath
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$plugin = Join-Path $repo 'StatsPlus\bin\Release\net48\StatsPlus.dll'
$ArchivePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ArchivePath)

if (!(Test-Path -LiteralPath $plugin -PathType Leaf) -or (Get-Item -LiteralPath $plugin).Length -eq 0) {
    throw "Missing or empty package file: $plugin"
}

# Only ship StatsPlus. SimHub supplies the runtime libraries and SDK assemblies.
$zip = [System.IO.Compression.ZipFile]::Open($ArchivePath, 'Create')
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $plugin, 'StatsPlus.dll') | Out-Null
} finally {
    $zip.Dispose()
}

$zip = [System.IO.Compression.ZipFile]::OpenRead($ArchivePath)
try {
    $entry = $zip.GetEntry('StatsPlus.dll')
    if ($zip.Entries.Count -ne 1 -or !$entry -or $entry.Length -ne (Get-Item -LiteralPath $plugin).Length) {
        throw "Expected only StatsPlus.dll at the root of $ArchivePath"
    }
} finally {
    $zip.Dispose()
}

$hash = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path -Leaf $ArchivePath)" | Set-Content -LiteralPath "$ArchivePath.sha256" -Encoding ascii
Write-Host "Verified StatsPlus.dll in $ArchivePath"
