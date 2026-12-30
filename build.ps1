param([Parameter(Mandatory)][string]$GamePath)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content "$PSScriptRoot/manifest.json" -Raw | ConvertFrom-Json
# BSIPA uses numeric components, so January 5 is 105, not 0105.
if ($manifest.version -notmatch '^([1-9][0-9]{3})\.([1-9][0-9]{2,3})\.([1-9][0-9]*)$') {
    throw 'Expected BSIPA version YYYY.MDD.build or YYYY.MMDD.build'
}
$date = [datetime]::ParseExact($Matches[1] + $Matches[2].PadLeft(4, '0'), 'yyyyMMdd', [cultureinfo]::InvariantCulture)
$releaseVersion = $date.ToString('yyyy.MM.dd', [cultureinfo]::InvariantCulture) + '.' + $Matches[3]
if ([long]$Matches[3] -gt 65534) { throw 'Build number exceeds the .NET assembly version limit (65534).' }
$version = $manifest.version
$id = $manifest.id
$managed = Join-Path $GamePath 'Beat Saber_Data/Managed'
$refs = 'mscorlib','System','System.Core','netstandard','IPA.Loader','UnityEngine','UnityEngine.CoreModule','Unity.InputSystem','UnityEngine.UI','Unity.TextMeshPro','UnityEngine.PhysicsModule','HMLib','UnityEngine.XRModule','UnityEngine.SubsystemsModule','UnityEngine.AnimationModule','Newtonsoft.Json','System.Runtime' |
    ForEach-Object { "/r:$managed/$_.dll" }
$refs += "/r:$GamePath/Libs/FinalIK.dll","/r:$GamePath/Libs/0Harmony.dll","/r:$GamePath/Plugins/CustomAvatar.dll","/r:$GamePath/Plugins/BSML.dll"
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$dist = "$PSScriptRoot/dist"
New-Item -ItemType Directory "$dist/Plugins" -Force | Out-Null
$zip = "$dist/$id-$releaseVersion-bs$($manifest.gameVersion)-1.43.0.zip"
$stage = New-Item -ItemType Directory -Path "$dist/build-$([guid]::NewGuid())"
$dll = Join-Path $stage.FullName "$id.dll"
$info = Join-Path $stage.FullName 'AssemblyInfo.g.cs'
$package = Join-Path $stage.FullName 'package.zip'
try {
    # CLR assembly identities always have a fourth (revision) component.
    @"
[assembly: System.Reflection.AssemblyVersion("$version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$version")]
[assembly: System.Reflection.AssemblyInformationalVersion("$version")]
"@ | Set-Content -LiteralPath $info -Encoding utf8
    $resources = @(
        "/resource:$PSScriptRoot/src/Menu.bsml,Rycia.ExtendedTracking.Menu.bsml"
        "/resource:$PSScriptRoot/manifest.json,Rycia.ExtendedTracking.manifest.json"
        "/resource:$PSScriptRoot/LICENSE,Rycia.ExtendedTracking.LICENSE.txt"
    )
    $sources = Get-ChildItem "$PSScriptRoot/src/*.cs" | ForEach-Object FullName
    & dotnet $csc /nologo /target:library /nostdlib /optimize /deterministic "/out:$dll" @resources @refs $info @sources
    if ($LASTEXITCODE) { throw 'Compilation failed' }

    $archive = [IO.Compression.ZipFile]::Open($package, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,"Plugins/$id.dll") | Out-Null
    } finally { $archive.Dispose() }

    # Check the finished archive before replacing either output.
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        if ($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -cne "Plugins/$id.dll") {
            throw "Expected exactly Plugins/$id.dll in the BeatMods ZIP."
        }
        $stream = $archive.Entries[0].Open()
        try { $packedHash = (Get-FileHash -InputStream $stream).Hash }
        finally { $stream.Dispose() }
        if ($packedHash -ne (Get-FileHash -LiteralPath $dll).Hash) { throw 'Packaged DLL differs from compiled DLL.' }
    } finally { $archive.Dispose() }
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
    $metadata = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
    if ($assembly.Version.ToString() -ne "$version.0" -or $metadata.FileVersion -ne $version -or $metadata.ProductVersion -ne $version) {
        throw "Assembly, file and product versions must match BSIPA $version."
    }
    Move-Item -LiteralPath $dll -Destination "$dist/Plugins/$id.dll" -Force
    Move-Item -LiteralPath $package -Destination $zip -Force
} finally {
    foreach ($path in $info, $dll, $package) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    [IO.Directory]::Delete($stage.FullName)
}
Get-FileHash $zip
