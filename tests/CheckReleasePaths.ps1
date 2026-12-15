#requires -Version 7.2
param([string] $Dll = (Join-Path $PSScriptRoot '../bin/Release/win-x64/LocalToolkit.dll'))

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Test-LocalDebugPath([string] $Path) {
    # Roslyn maps source roots to /_/, /_1/, etc. Treat those as virtual paths.
    $normalized = [Uri]::UnescapeDataString($Path).Replace('\', '/')
    return $normalized -match '^(?:[a-z]:|file:|/(?!_\d*/))'
}

$codeViews = $documents = $links = 0
$badCodeViews = $badDocuments = $badLinks = 0
$sourceLinkId = [guid]'cc110556-a091-4d38-9fec-25ab9a351a6a'
$stream = $pe = $null
try {
    $stream = (Get-Item -LiteralPath $Dll).OpenRead()
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    foreach ($entry in $pe.ReadDebugDirectory()) {
        if ($entry.Type -eq 'CodeView') {
            $codeViews++
            if (Test-LocalDebugPath $pe.ReadCodeViewDebugDirectoryData($entry).Path) { $badCodeViews++ }
        }
        if ($entry.Type -ne 'EmbeddedPortablePdb') { continue }
        $provider = $pe.ReadEmbeddedPortablePdbDebugDirectoryData($entry)
        try {
            $pdb = $provider.GetMetadataReader()
            foreach ($handle in $pdb.Documents) {
                $documents++
                if (Test-LocalDebugPath $pdb.GetString($pdb.GetDocument($handle).Name)) { $badDocuments++ }
            }
            # Source archives built without Git metadata may have no Source Link record.
            foreach ($handle in $pdb.CustomDebugInformation) {
                $record = $pdb.GetCustomDebugInformation($handle)
                if ($pdb.GetGuid($record.Kind) -ne $sourceLinkId) { continue }
                $json = [Text.Encoding]::UTF8.GetString($pdb.GetBlobBytes($record.Value))
                $map = ConvertFrom-Json -InputObject $json -AsHashtable
                foreach ($pair in $map.documents.GetEnumerator()) {
                    $links++
                    if ((Test-LocalDebugPath $pair.Key) -or (Test-LocalDebugPath $pair.Value)) { $badLinks++ }
                }
            }
        } finally { $provider.Dispose() }
    }
} catch {
    # Exception messages and paths can themselves expose the machine being checked.
    Write-Output 'FAIL Cannot read DLL or debug metadata.'
    exit 1
} finally {
    if ($pe) { $pe.Dispose() }
    if ($stream) { $stream.Dispose() }
}

if (!$codeViews -or !$documents) {
    Write-Output 'FAIL Expected CodeView and embedded PDB documents.'
    exit 1
}
if ($badCodeViews + $badDocuments + $badLinks) {
    Write-Output "FAIL Local paths in CodeView=$badCodeViews PDB=$badDocuments SourceLink=$badLinks"
    exit 1
}
Write-Output "PASS No local paths in CodeView=$codeViews PDB=$documents SourceLink=$links"
exit 0
