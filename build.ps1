param(
    [Parameter(Mandatory)][string]$GamePath,
    [string]$LegacyGamePath,
    [switch]$ModernOnly
)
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
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$dist = "$PSScriptRoot/dist"
if (!$LegacyGamePath) {
    $LegacyGamePath = Join-Path (Split-Path (Resolve-Path -LiteralPath $GamePath).Path) '1.29.1'
}
if (!$ModernOnly -and !(Test-Path -LiteralPath "$LegacyGamePath/Beat Saber_Data/Managed/SteamVR.dll")) {
    throw "Specify -LegacyGamePath for a modded 1.29.1 instance, or use -ModernOnly."
}

function Build-TrackerPackage([string]$GamePath, [bool]$Legacy) {
    $managed = Join-Path $GamePath 'Beat Saber_Data/Managed'
    $refs = 'mscorlib','System','System.Core','IPA.Loader','UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','Unity.TextMeshPro','UnityEngine.PhysicsModule','HMLib','UnityEngine.XRModule','UnityEngine.SubsystemsModule','UnityEngine.AnimationModule','Newtonsoft.Json','System.Runtime' |
        ForEach-Object { "/r:$managed/$_.dll" }
    $refs += "/r:$GamePath/Libs/0Harmony.dll","/r:$GamePath/Plugins/CustomAvatar.dll","/r:$GamePath/Plugins/BSML.dll"

    if ($Legacy) {
        $refs += "/r:$GamePath/Libs/netstandard.dll", "/r:$managed/FinalIK.dll", "/r:$managed/SteamVR.dll", "/r:$managed/UnityEngine.VRModule.dll", '/define:LEGACY_129'
    } else {
        $refs += "/r:$managed/netstandard.dll", "/r:$GamePath/Libs/FinalIK.dll", "/r:$managed/Unity.InputSystem.dll"
    }
    $target = if ($Legacy) { '1.29.1' } else { "$($manifest.gameVersion)-1.43.0" }
    $output = if ($Legacy) { "$dist/legacy" } else { $dist }
    $zip = "$dist/$id-$releaseVersion-bs$target.zip"
    $stage = New-Item -ItemType Directory -Path "$staging/$target"
    $manifestPath = "$PSScriptRoot/manifest.json"
    $legacyManifest = Join-Path $stage.FullName 'legacy.json'
    $dll = Join-Path $stage.FullName "$id.dll"
    $info = Join-Path $stage.FullName 'AssemblyInfo.g.cs'
    $package = Join-Path $stage.FullName 'package.zip'
    # CLR assembly identities always have a fourth (revision) component.
    @"
[assembly: System.Reflection.AssemblyVersion("$version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$version")]
[assembly: System.Reflection.AssemblyInformationalVersion("$version")]
"@ | Set-Content -LiteralPath $info -Encoding utf8
    if ($Legacy) {
        # 1.29.1 ships FinalIK as a game assembly, without an IPA manifest.
        $legacyData = Get-Content $manifestPath -Raw | ConvertFrom-Json
        $legacyData.gameVersion = $target
        $legacyData.dependsOn.BeatSaberMarkupLanguage = '^1.6.10'
        $legacyData.dependsOn.CustomAvatar = '=5.3.2'
        $legacyData.dependsOn.PSObject.Properties.Remove('FinalIK')
        $legacyData | ConvertTo-Json -Depth 6 | Set-Content $legacyManifest -Encoding utf8NoBOM
        $manifestPath = $legacyManifest
    }
    $resources = @(
        "/resource:$PSScriptRoot/src/Menu.bsml,Rycia.ExtendedTracking.Menu.bsml"
        "/resource:$manifestPath,Rycia.ExtendedTracking.manifest.json"
        "/resource:$PSScriptRoot/LICENSE,Rycia.ExtendedTracking.LICENSE.txt"
    )
    $sources = Get-ChildItem "$PSScriptRoot/src/*.cs" | ForEach-Object FullName
    & dotnet $csc /nologo /target:library /nostdlib /optimize /deterministic "/out:$dll" @resources @refs $info @sources
    if ($LASTEXITCODE) { throw 'Compilation failed' }

    & "$PSScriptRoot/tests/CheckPackage.ps1" -GamePath $GamePath -Dll $dll -Legacy $Legacy -Version $version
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
    [pscustomobject]@{ Dll=$dll; Package=$package; Output=$output; Zip=$zip }
}

# Finish compiling and validating both builds before replacing either release.
$staging = (New-Item -ItemType Directory -Path "$dist/build-$([guid]::NewGuid())" -Force).FullName
try {
    $builds = @(
        if (!$ModernOnly) { Build-TrackerPackage $LegacyGamePath $true }
        Build-TrackerPackage $GamePath $false
    )
    foreach ($build in $builds) {
        $plugins = Join-Path $build.Output 'Plugins'
        New-Item -ItemType Directory $plugins -Force | Out-Null
        Move-Item -LiteralPath $build.Dll -Destination "$plugins/$id.dll" -Force
        Move-Item -LiteralPath $build.Package -Destination $build.Zip -Force
        Get-FileHash -LiteralPath $build.Zip
    }
} finally {
    # Clean only known build files under this invocation's private directory.
    foreach ($stage in Get-ChildItem -LiteralPath $staging -Directory) {
        foreach ($file in 'AssemblyInfo.g.cs', "$id.dll", 'package.zip', 'legacy.json') {
            $path = Join-Path $stage.FullName $file
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        }
        [IO.Directory]::Delete($stage.FullName)
    }
    [IO.Directory]::Delete($staging)
}
