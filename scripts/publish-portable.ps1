param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publishDir = Join-Path $artifacts 'publish/DelphiBuilder-win-x64'
$project = Join-Path $root 'DelphiBuilder/DelphiBuilder.csproj'
$zip = Join-Path $artifacts 'DelphiBuilder-win-x64.zip'
$manifest = [IO.Path]::GetTempFileName()
$tempZip = "$zip.tmp"
try {
    $options = if ($NoBuild) { @('--no-build', '--no-restore') } else { @() }
    dotnet publish $project -c Release -p:PublishProfile=Portable "-p:PortableManifest=$manifest" @options
    if ($LASTEXITCODE -ne 0) { throw "Portable publish failed (exit $LASTEXITCODE)." }

    # Only files from this publish may enter the archive, even when the output directory has been used to run the app.
    $entries = [IO.File]::ReadAllLines($manifest)
    foreach ($required in 'DelphiBuilder.exe', 'DelphiBuilder.runtimeconfig.json', 'LICENSE', 'THIRD-PARTY-NOTICES.txt') {
        if ($entries -notcontains $required) { throw "Missing published file: $required" }
    }
    if ($entries -match '\.(db|sqlite3?)(-(wal|shm|journal))?$') { throw 'User databases must not be included in the package.' }
    $runtime = [IO.File]::ReadAllText((Join-Path $publishDir 'DelphiBuilder.runtimeconfig.json')) | ConvertFrom-Json
    if ($runtime.runtimeOptions.framework.name -ne 'Microsoft.NETCore.App' -or $runtime.runtimeOptions.includedFrameworks) {
        throw 'Expected a framework-dependent .NET application.'
    }

    $stream = [IO.File]::Create($tempZip)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($entry in $entries) {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $publishDir $entry), $entry.Replace('\', '/'))
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    [IO.File]::Move($tempZip, $zip, $true)
    Write-Output $zip
} finally {
    [IO.File]::Delete($manifest)
    [IO.File]::Delete($tempZip)
}
