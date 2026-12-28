param([Parameter(Mandatory)][string]$GamePath)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content "$PSScriptRoot/manifest.json" -Raw | ConvertFrom-Json
$id = $manifest.id
$managed = Join-Path $GamePath 'Beat Saber_Data/Managed'
$refs = 'mscorlib','System','System.Core','netstandard','IPA.Loader','UnityEngine','UnityEngine.CoreModule','Unity.InputSystem','System.Runtime' |
    ForEach-Object { "/r:$managed/$_.dll" }
$refs += "/r:$GamePath/Libs/FinalIK.dll"
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$dist = "$PSScriptRoot/dist"
New-Item -ItemType Directory "$dist/Plugins" -Force | Out-Null
$dll = "$dist/Plugins/$id.dll"
& dotnet $csc /nologo /target:library /nostdlib /optimize /deterministic "/out:$dll" "/resource:$PSScriptRoot/manifest.json,Rycia.ExtendedTracking.manifest.json" @refs "$PSScriptRoot/src/ExtraGoals.cs" "$PSScriptRoot/src/Plugin.cs"
if ($LASTEXITCODE) { throw 'Compilation failed' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$dist/$id-$($manifest.version)-bs$($manifest.gameVersion).zip"
$stream = [IO.File]::Create($zip)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,"Plugins/$id.dll") | Out-Null
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$PSScriptRoot/LICENSE","Docs/$id/LICENSE.txt") | Out-Null
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
Get-FileHash $zip
