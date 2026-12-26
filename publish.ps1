# Builds the release: the two programs in dist\win-x64 and dist\PlasmaBar-Setup.exe,
# which contains both. They include .NET, so the target PC needs nothing installed.
# The programs are not compressed: unpacking in memory would cost about 85 MB of RAM
# all day. Only the setup is.
param([string]$Output = (Join-Path $PSScriptRoot 'dist\win-x64'))

$ErrorActionPreference = 'Stop'

foreach ($project in 'PlasmaBar', 'PlasmaBar.Guard') {
    dotnet publish (Join-Path $PSScriptRoot "src\$project\$project.csproj") -c Release -r win-x64 `
        --self-contained true -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -o $Output
    if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
}

$setupOutput = Split-Path $Output
$payload = Join-Path $setupOutput 'payload.zip'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $payload) { Remove-Item $payload }
$zip = [IO.Compression.ZipFile]::Open($payload, 'Create')
try {
    foreach ($file in 'PlasmaBar.exe', 'PlasmaBar.Guard.exe') {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $Output $file), $file, 'Optimal')
    }
}
finally { $zip.Dispose() }

dotnet build (Join-Path $PSScriptRoot 'src\PlasmaBar.Setup\PlasmaBar.Setup.csproj') -c Release `
    "-p:Payload=$payload" -p:DebugType=None --no-incremental
if ($LASTEXITCODE -ne 0) { throw 'Building the setup failed.' }
Copy-Item (Join-Path $PSScriptRoot 'src\PlasmaBar.Setup\bin\Release\net48\PlasmaBar-Setup.exe') $setupOutput
Remove-Item $payload

Write-Host "`nReady: $(Join-Path $setupOutput 'PlasmaBar-Setup.exe')"
