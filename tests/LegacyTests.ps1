# Run in a fresh PowerShell 7 process. Only managed math is used outside Unity.
param([Parameter(Mandatory)][string]$GamePath)
$ErrorActionPreference = 'Stop'
$managed = "$GamePath/Beat Saber_Data/Managed"
$dll = "$PSScriptRoot/../dist/legacy/Plugins/CustomAvatarExtendedTrackerSupport.dll"
foreach ($file in "$managed/UnityEngine.CoreModule.dll", "$managed/UnityEngine.AnimationModule.dll",
    "$managed/HMLib.dll", "$GamePath/Plugins/CustomAvatar.dll", "$managed/FinalIK.dll",
    "$managed/SteamVR.dll", "$managed/UnityEngine.XRModule.dll", "$managed/UnityEngine.UI.dll",
    "$GamePath/Plugins/BSML.dll", $dll) {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $file).Path)
}

$bridge = [Rycia.ExtendedTracking.TrackerBridge]
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$index = $bridge.GetMethod('BaseIndex',$flags)
$roles = @{ Waist=7; LeftFoot=8; RightFoot=9 }
foreach ($device in [Enum]::GetValues([CustomAvatar.Tracking.DeviceUse])) {
    $expected = $roles[$device.ToString()] ?? -1
    if ($index.Invoke($null,@($device)) -ne $expected) { throw "Wrong role for $device" }
}

# A tracker pointing right must turn a forward mount offset to the right.
# Rotate the other way in the calibration offset to recover the neutral pose.
$offset = $bridge.GetMethod('ApplyOffset',$flags)
foreach ($scale in 0.7,0.8775,1,1.35) {
    foreach ($degrees in -180..180) {
        $radians = $degrees * [math]::PI / 180
        $y = [math]::Sin($radians/2)
        $w = [math]::Cos($radians/2)
        $sensor = [UnityEngine.Pose]::new([UnityEngine.Vector3]::new(-0.3,$scale,0.2),
            [UnityEngine.Quaternion]::new(0,$y,0,$w))
        $mount = [UnityEngine.Pose]::new([UnityEngine.Vector3]::new(0,0,0.1),
            [UnityEngine.Quaternion]::new(0,-$y,0,$w))
        $result = $offset.Invoke($null,@($sensor,$mount))
        if ([math]::Abs($result.position.x + 0.3 - 0.1*[math]::Sin($radians)) -gt 0.00001 -or
            [math]::Abs($result.position.y - $scale) -gt 0.00001 -or
            [math]::Abs($result.position.z - 0.2 - 0.1*[math]::Cos($radians)) -gt 0.00001 -or
            [math]::Abs($result.rotation.w - 1) -gt 0.00001) { throw "Offset failed at $degrees degrees" }
    }
}

$names = $bridge.GetField('Sources',$flags).GetValue($null)
$role = $bridge.Assembly.GetType('Rycia.ExtendedTracking.SteamPoses').GetMethod('Role',$flags)
foreach ($serial in 'human://LEFT_KNEE','human://RIGHT_FOOT','human://CHEST','human://LEFT_ANKLE','human://UPPER_CHEST') {
    $name = $serial.Substring(8).Replace('_','')
    if ($role.Invoke($null,@($serial,$names)) -ne ($names.IndexOf(($names -eq $name)[0]))) { throw "Role mismatch for $serial" }
}

foreach ($style in 1,2) {
    foreach ($buttons in 0..15) {
        $gate = [Rycia.ExtendedTracking.StartGate]::new()
        if ($gate.Start($style,$buttons,0)) { throw 'A held button started capture' }
        [void]$gate.Start($style,0,0)
        $expected = if ($style -eq 1) { $buttons -ne 0 } else { ($buttons -band 3) -and ($buttons -band 12) }
        if ($gate.Start($style,$buttons,1) -ne $expected) { throw "Gate failed for $style / $buttons" }
    }
}
'PASS legacy device routing, 1444 offset transforms, SteamVR roles and 32 calibration input combinations'
