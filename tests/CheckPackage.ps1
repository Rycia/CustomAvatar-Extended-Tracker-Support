# Validate the DLL without launching Unity. Use BSIPA's actual version parser.
param(
    [Parameter(Mandatory)][string]$GamePath,
    [Parameter(Mandatory)][string]$Dll,
    [Parameter(Mandatory)][bool]$Legacy,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom("$GamePath/Libs/Mono.Cecil.dll")
[void][Reflection.Assembly]::LoadFrom("$GamePath/Libs/Hive.Versioning.dll")

function Read-PluginManifest($assembly) {
    $resources = @($assembly.MainModule.Resources | Where-Object Name -like '*.manifest.json')
    if ($resources.Count -ne 1) { throw "Expected one embedded manifest in $($assembly.Name)" }
    [Text.Encoding]::UTF8.GetString($resources[0].GetResourceData()).TrimStart([char]0xfeff) | ConvertFrom-Json
}

function Test-PluginMethod($module, $className, $methodName, $signature) {
    $type = $module.GetType($className)
    $methods = @($type.Methods | Where-Object {
        $_.Name -ceq $methodName -and (($_.Parameters | ForEach-Object { $_.ParameterType.FullName }) -join ',') -ceq $signature
    })
    if ($methods.Count -ne 1) { throw "Missing or ambiguous $className.$methodName($signature)" }
}

# Resolve against this instance only. Loading the two plugin assemblies
# into one CLR context would conflate their identical assembly identities.
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
foreach ($path in $resolver.GetSearchDirectories()) { $resolver.RemoveSearchDirectory($path) }
foreach ($path in "$GamePath/Beat Saber_Data/Managed","$GamePath/Plugins","$GamePath/Libs") {
    $resolver.AddSearchDirectory($path)
}
$reader = [Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver = $resolver
$plugin = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Dll,$reader)
try {
    foreach ($member in $plugin.MainModule.GetMemberReferences()) {
        if ($member.DeclaringType.Scope.Name -in 'mscorlib','System','netstandard') { continue }
        if (!$member.Resolve()) { throw "Unresolved reference $($member.FullName) in $GamePath" }
    }
    $data = Read-PluginManifest $plugin
    $expected = if ($Legacy) { '1.29.1' } else { '1.37.1' }
    if ($data.gameVersion -cne $expected -or $data.version -cne $Version -or $data.id -cne $plugin.Name.Name) {
        throw "Incorrect embedded target, version or plugin ID in $Dll"
    }
    $references = $plugin.MainModule.AssemblyReferences.Name
    if (($references -contains 'SteamVR') -ne $Legacy -or
        ($references -contains 'Unity.InputSystem') -eq $Legacy -or
        ($data.dependsOn.PSObject.Properties.Name -contains 'FinalIK') -eq $Legacy) {
        throw "Wrong game dependencies for $expected"
    }
    if ($Legacy) {
        # BSML 1.6 silently drops array options, then fails during dropdown setup.
        $resource = $plugin.MainModule.Resources | Where-Object Name -eq 'Rycia.ExtendedTracking.Menu.bsml'
        [xml]$layout = [Text.Encoding]::UTF8.GetString($resource.GetResourceData()).TrimStart([char]0xfeff)
        $menu = $plugin.MainModule.GetType('Rycia.ExtendedTracking.Menu')
        foreach ($dropdown in $layout.SelectNodes('//dropdown-list-setting')) {
            $name = $dropdown.GetAttribute('options')
            $options = $menu.Properties | Where-Object Name -CEQ $name
            if ($options.PropertyType.FullName -cne 'System.Collections.Generic.List`1<System.Object>') {
                throw "Legacy BSML requires List<object> for dropdown $name"
            }
        }
    }
    $ranges = @{}
    foreach ($dependency in $data.dependsOn.PSObject.Properties) {
        $ranges[$dependency.Name] = [Hive.Versioning.VersionRange]::new([Hive.Utilities.StringView]::new($dependency.Value))
    }
    foreach ($name in 'BSML','CustomAvatar') {
        $dependency = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$GamePath/Plugins/$name.dll")
        try {
            $installed = Read-PluginManifest $dependency
            $actual = [Hive.Versioning.Version]::new([Hive.Utilities.StringView]::new($installed.version))
            if (!$ranges.ContainsKey($installed.id) -or !$ranges[$installed.id].Matches($actual)) {
                throw "Incompatible $name $actual for $expected"
            }
            if ($Legacy -and $name -eq 'CustomAvatar') {
                $module = $dependency.MainModule
                Test-PluginMethod $module CustomAvatar.Avatar.AvatarSpawner SpawnAvatar 'CustomAvatar.Avatar.AvatarPrefab,CustomAvatar.Tracking.IAvatarInput,UnityEngine.Transform'
                Test-PluginMethod $module CustomAvatar.Avatar.AvatarIK UpdateSolverTargets ''
                Test-PluginMethod $module CustomAvatar.UI.SettingsViewController DidActivate 'System.Boolean,System.Boolean,System.Boolean'
                Test-PluginMethod $module CustomAvatar.Utilities.TrackingHelper ApplyFloorScaling 'CustomAvatar.Avatar.SpawnedAvatar,UnityEngine.Vector3&'
                foreach ($method in 'TryGetPose','TryGetRawPose') {
                    Test-PluginMethod $module CustomAvatar.Player.VRPlayerInputInternal $method 'CustomAvatar.Tracking.DeviceUse,UnityEngine.Pose&'
                }
            }
        } finally { $dependency.Dispose() }
    }
} finally {
    $plugin.Dispose()
    $resolver.Dispose()
}
