# Run with PowerShell 7 on the target OS.
param([string]$Runtime = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier)

$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot "bin/portable/$Runtime"
foreach ($project in 'Cli', 'Gui') {
    $arguments = @(
        'publish', "$PSScriptRoot/$project", '-c', 'Release', '-r', $Runtime, '-o', $output,
        '-p:PublishAot=true', '-p:OptimizationPreference=Size',
        '-p:DebugSymbols=false', '-p:CopyOutputSymbolsToPublishDirectory=false'
    )
    dotnet @arguments
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
Write-Host $output
