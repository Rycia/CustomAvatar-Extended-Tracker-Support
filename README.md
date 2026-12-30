# CustomAvatar Extended Tracker Support

[![Download](https://img.shields.io/github/v/release/Rycia/CustomAvatar-Extended-Tracker-Support?label=Download&color=167c68)](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases/latest)
![Beat Saber](https://img.shields.io/badge/Beat_Saber-PC_1.29.1%20%7C%201.37.1--1.43.0-2266bb)
![Custom Avatars](https://img.shields.io/badge/Custom_Avatars-5.3.2%20%7C%205.4.x-7046ab)
[![License](https://img.shields.io/badge/license-MIT-444)](LICENSE)

Give your Beat Saber avatar more of your real movement. Guide its elbows and knees with tracker positions and turn its chest with your torso. Shoulders can follow real trackers or move with your reach. Every body tracker is optional.

**[Download the mod](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases/latest)** · [Install with BSManager](#install-with-bsmanager) · [Calibration](#calibration) · [Report a problem](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/issues/new)

This community BSIPA plugin extends [Custom Avatars](https://github.com/nicoco007/BeatSaberCustomAvatars). It works with the active player's compatible VRIK avatar without requiring an avatar rebuild, specific bone names, or Dynamic Bones.

## Choose your trackers

With a headset, two controllers, waist and both feet as the usual six points, these are a few possible combinations.

| Points | Extra roles | What changes |
| --- | --- | --- |
| 6 | None | Waist and feet anchor the lower body |
| 7 | Chest | Your torso can turn independently of your head |
| 8 | Both elbows | Your arm bend follows your elbows |
| 9 | Chest and both knees | Torso direction and knee bend follow your movement |
| 10 | Both elbows and both knees | All four limb bends follow your movement |
| 11 | Chest, both elbows and both knees | Both arms, legs and torso are tracked |
| 13 | Chest, paired elbows, knees and ankles | Ten body roles plus headset and controllers. Lower legs and feet can rotate independently |

Each side works independently. A single left elbow tracker can be your seventh point. On an avatar with no upper chest bone, an upper chest signal can guide the chest. A spine input is separate.

## Compatibility

The modern DLL covers the five PC versions below. Use the dependencies for your own game version. Each ZIP contains only Extended Tracker Support.

| Beat Saber | Custom Avatars | BSML | SiraUtil |
| --- | --- | --- | --- |
| 1.37.1 | 5.4.1 | 1.11.4 | 3.1.11 |
| 1.39.1 | 5.4.6 | 1.12.4 | 3.1.14 |
| 1.40.8 | 5.4.10 | 1.12.5 | 3.2.1 |
| 1.41.1 | 5.4.13 | 1.14.1 | 3.4.0 rebuilt for 1.41.1 |
| 1.43.0 | 5.4.13 | 1.14.1 | 3.4.0 |

**Beat Saber 1.41.1** needs particular care. The test instance used a [local build of SiraUtil 3.4.0 for 1.41.1](https://github.com/Rycia/BS-Face-Tracking/blob/main/docs/Compatibility.md#beat-saber-1411). The standard 1.42 build looks for UnityXRHelper in a different assembly. First verify that Custom Avatars can load your avatar on its own.

**Beat Saber 1.29.1** has a separate experimental build for Custom Avatars **5.3.2**, BSML **1.6.10**, BSIPA **4.3.6** and SiraUtil **3.1.2**. Install the dependencies required by Custom Avatars, including DynamicOpenVR. The game already includes FinalIK. The legacy adapter reads the game's OpenVR session for extra trackers and uses Custom Avatars for the local player's head, hands and fallback waist and foot poses. OpenXR Tracker Profiles is unnecessary on this version. The legacy build loaded a compatible avatar and detected ten tracker roles in the game. Use an avatar exported for the older Unity version. Some newer avatar bundles fail to load on 1.29.1.

## Install with BSManager

1. Select a [compatible PC instance](#compatibility) and install BSIPA, BSML, [Custom Avatars](https://github.com/nicoco007/BeatSaberCustomAvatars/releases) and its dependencies. Modern instances need FinalIK. For native OpenXR tracker roles on modern versions, install OpenXR Tracker Profiles where available. Run the modded game once, then close it.
2. Choose the ZIP for that instance on the [releases page](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases). Use `-bs1.29.1.zip` for legacy or `-bs1.37.1-1.43.0.zip` for modern. Both builds have the same plugin ID and filename, so install only one per instance. GitHub's **Source code** archives omit the DLL.
3. [Drag the release ZIP onto the Mods tab](https://github.com/Zagrios/bs-manager/wiki/install-mods-on-your-version) for that instance. For manual installation, extract it into the game folder containing `Beat Saber.exe`.
4. Check that `Plugins/CustomAvatarExtendedTrackerSupport.dll` exists. Remove any earlier `Sombre11.dll` prototype from that instance before launching.

The ZIP is for manual import. Availability in a mod manager's searchable catalog is separate. To uninstall, close the game and remove `Plugins/CustomAvatarExtendedTrackerSupport.dll`.

## Calibration

Open **Avatars → Tracking** on the left. The central mirror stays visible. The preview hides the standard calibration controls after its panel loads.

1. Assign roles and reset your tracker software. An avatar without an extension profile starts with head and hands. Select **Calibrate** even for arms and height alone.
2. Stand upright with feet slightly apart. Extend your arms sideways in a T-pose, palms down. Face any direction. The gold reference follows your head position and yaw. The mod reads arm height and leg landmarks from the avatar prefab when available, so crouching while the avatar loads does not change the T-pose. Cyan shows the sensors.
3. The default timer gives you five seconds. For **One-hand trigger**, release the menu click and then squeeze a grip or trigger on either hand. Each control arms independently on release. **Two-hand trigger** accepts any simultaneous grip or trigger combination across both hands. Hold still for a little over half a second after starting capture.
4. Check the live joint markers with a squat, knee lift and overhead reach. Use **Full body tracking** to switch to head and hands without losing the profile.

The pose measures eye height and controller span. With a calibrated waist tracker, pelvis rotation follows that tracker in the avatar’s own bone axes. With two level feet it estimates floor height assuming ankle sensors 8 cm above the floor. Adjust eye height, each arm's length symmetrically and leg length in centimetres. Lengthening the legs moves the pelvis up by the same amount while holding the spine in place. Arm reach can extend each calibrated segment to 120%. Beyond that limit the controller can move ahead of the avatar’s hand. The grip follows Beat Saber’s adjusted controller view anchor and uses the handle mesh center when available. The mod applies the avatar’s scaled wrist offset at the grip center. Without an authored offset, it uses the base of the middle finger when available and otherwise the wrist. Hand rotation follows the full Custom Avatars controller target, including extreme tilts. On readable meshes with a direct forearm-to-hand chain, the mod spreads wrist twist along the forearm on a temporary mesh copy. Other rigs retain the single-bone fallback with up to 80° of forearm roll when bind poses are available. The hand retains the full controller rotation. Near full extension, a calibrated elbow tracker can guide upper-arm rotation when the elbow position alone is ambiguous. Knee direction follows the full calibrated waist orientation, including when reclining. A bent knee gives priority to the calibrated tracker position as it moves in or out. Near extension the solver blends in tracker rotation. On rigs with leg bind poses, the thigh and shin share a knee hinge even when the legs cross. Tracked feet keep their calibrated rotation through weight shifts. On rigs with toe bones directly attached to the feet, tracked feet also preserve the avatar’s original local toe angle. Only untracked feet fade toward the shin-relative rest pose above 80°. The head follows the headset rotation in the avatar's bone axes while retaining the solved position. When you recline, the chest can correct lateral belt tilt independently of either leg. The correction fades out on your side and while standing. With straight legs, a lateral tracker movement can add up to 3.5% to the leg chain to allow bending while keeping the ankle planted.

Settings and per-avatar poses live in `UserData/ExtendedTrackers.json`. Calibration also updates Custom Avatars’ automatic offsets and player eye height. Manual records are retained. **Reset** clears the current extension profile. Recalibrate after moving straps or changing assignments.

### Elbows without trackers

**Emulated elbows** is on by default and works with just the headset and controllers, including when full-body tracking is off. Each arm uses its own tracker once calibrated and available. If the signal drops, the estimate takes over on that side. Turn the option off to use the previous bend behavior for untracked arms. **Arms strength** controls the contribution from actual trackers.

The estimate uses the torso, reach and hand direction. Turning your palm mostly rolls the forearm. Shoulder motion follows its existing slider. The solver can steer the elbow around an approximate rib cage, but cannot infer an exact elbow pose or guarantee clearance for every avatar. In a conflicting pose it prioritizes a stable bend and the existing hand target within the arm's reach.

### Legs without trackers

**Emulated legs** is on by default, including with full-body tracking off. Your feet stay planted during glances and small dodges. Lowering your headset bends your knees forward and shifts your hips back. The hips turn smoothly while the feet take alternating steps. Hold a lean and the feet will step back under you. Larger leans trigger a quicker response, with a small neutral zone for natural sway. XR origin changes, room adjustments and abrupt space-drag jumps reset the stance immediately. Gradual space changes use the same timing as a lean. The estimate assumes standing play and treats a low headset as a squat, including when seated.

A relaxed pair of hands helps distinguish a glance from a turn. The headset supplies the stepping direction. Turning both hands together around your body can twist the chest while your head and feet stay forward. A short motion filter rejects ordinary cuts and holds a twist through brief tracking noise. A slow paired swing can still look like a stretch. Untracked torso segments keep their scaled rest lengths during motion, including any leg/torso length adjustment. If a deep lean at full height exceeds leg reach, the heel can lift to keep the toes in contact.

**Hip shift** controls pelvic tilt as you transfer your weight. It defaults to 50%. Set it to zero to keep the hips level. Gradually raising your heels lets you stand on tiptoe before the feet lift. In a jump, the toes point down and ease back to neutral on landing.

The shoulders counterbalance side leans, and longer steps shift weight and roll the foot from push-off to landing. Raising the headset above standing height lifts both feet, including during upward space drag. Small height changes are ignored to keep the feet grounded during normal play.

A calibrated waist, knee, ankle or foot signal returns the lower body to the tracked solver. Turn off **Emulated legs** in **Tracking** to restore the previous untracked behavior.

### Tracker assignment

Leave **Automatic** for normal setups. Under **Tracker assignment**, select a body joint, browse with **Previous** or **Next**, then choose **Assign**. For example, map the Camera slot to UpperChest. **Automatic** restores the default for that joint. Recalibrate after a change. An explicit source takes precedence over its default destination.

- The installed OpenXR Tracker Profiles 1.0.0 advertises waist, chest, paired feet, knees, elbows, shoulders, camera and keyboard. Other source labels work only when exposed. The mod leaves the HMD and controllers in charge of head and hand targets.
- On 1.29.1, launch with SteamVR for extra tracker roles and serial assignment. Other backends can still use the head, hands and estimated limbs.
- On modern versions, the Windows SteamVR fallback reads generic trackers by serial from the installed SteamVR runtime when available. Browse sources to request device discovery, then cycle again after a few seconds. Serial mappings are local. Remove serials before sharing settings.
- The fallback expects SteamVR in the standard Steam installation under Program Files (x86), a running VR server and an available OpenVR background interface. It skips initialization if another component already loaded openvr_api.dll. Live SlimeVR emulation-on and emulation-off trials are still needed.
- When the SlimeVR desktop app is running and body tracking is on, the mod can read the local SolarXR feed at `ws://127.0.0.1:21110/`. It pairs each connected lower-leg IMU with SlimeVR's estimated ankle joint. The cyan ankle point is the computed joint location, not the position of the strap. Each foot can use its physical sensor's adjusted rotation before virtual foot planting. SteamVR or OpenXR continues to provide the standard foot role. Recalibrate once with these sensors awake after upgrading.
- SlimeVR's local feed supplements the two ankles and physical foot rotations only. Other roles need an exported tracker. A lost feed falls back to the standard roles. SteamVR bindings and SlimeVR settings are left alone.

## Compatibility and limits

- Requires a Custom Avatars VRIK rig with the relevant bones. A missing chest bone skips chest control without disabling the limbs. Static avatars and rigs without AvatarIK cannot use these goals.
- Elbows and knees guide the direction of the joint bend. Bone lengths and the other IK targets still constrain the final pose. The torso uses bounded pitch and yaw with a roll offset. Shoulder sensors guide the corresponding clavicle when available. The shoulder motion slider defaults to 25%. Set it to zero to turn off the extra shoulder movement.
- A stream that only sends OSC or VMC needs a separate way to expose devices to OpenXR or SteamVR.
- Desktop checks in all six games covered avatar binding, the Tracking tab, both dropdowns, mirror, calibration arming and solver updates. Headset tracking, timing and avatar fit need in-VR verification on each game version.

## Troubleshooting

Search the instance log for `[ExtendedTrackers]`. Check for `Attached to`, `Full Body Tracking tab ready` and `Tracked roles`. **Not bound** means the sensor is visible but the base solver target is missing.

Powering trackers on and off while playing depends on the XR runtime exposing device changes. A calibration interrupted by lost tracking times out after ten seconds and leaves the prior pose intact.

For [bug reports](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/issues/new), include game and mod versions, tracker software, expected roles, and the relevant log lines. Remove personal information before posting.

## Build and test

Use a .NET SDK and PowerShell 7 with modded 1.37.1 and 1.29.1 instances. One command builds both packages. The script finds the sibling `1.29.1` folder automatically.

```powershell
./build.ps1 -GamePath 'D:\BSManager\BSInstances\1.37.1'
```

For separate install roots, pass `-LegacyGamePath` with the 1.29.1 directory. Use `-ModernOnly` to work on the modern DLL without a legacy instance.

| Build | DLL directory | ZIP suffix in `dist/` |
| --- | --- | --- |
| Modern | `dist/Plugins/` | `-bs1.37.1-1.43.0.zip` |
| Legacy | `dist/legacy/Plugins/` | `-bs1.29.1.zip` |

The script derives both manifests from `manifest.json`. The `LEGACY_129` compilation symbol selects the 5.3.2 adapter. Both targets share the solver, tracker profiles, menu and release number. Each build checks the embedded dependencies with BSIPA's parser, verifies the packaged binary and checks the legacy hook signatures. A failed compile or validation leaves the existing packages in place. The build does not install either DLL.

Run the legacy routing, offset and calibration input tests from a fresh PowerShell 7 process after building.

```powershell
pwsh -File ./tests/LegacyTests.ps1 -GamePath 'D:\BSManager\BSInstances\1.29.1'
```

Before publishing, load each package in its target game. Check that a VRIK avatar binds, open **Avatars / Tracking**, confirm that the mirror stays visible, arm and cancel calibration, and return to the main menu. Verify the version in the IPA log and check for solver errors. Attach both verified ZIPs to the same GitHub release.

For the solver checks, place `src/LimbMath.cs`, `src/ExtraGoals.cs`, `src/Calibration.cs`, `tests/CalibrationTests.cs` and `tests/RoleTests.cs` in a Unity 2021.3 editor test project with FinalIK installed and run `-executeMethod RoleTests.Run` and `-executeMethod CalibrationTests.Run` in separate batch runs.

## Release numbering

GitHub tags and ZIP filenames use `YYYY.MM.DD.build`. Start at build 1 each day and increment it for every additional release that day. Use the same date and build for the three-part BSIPA version in `manifest.json`, combining the month and two-digit day into a single number without leading zeros.

| GitHub tag | BSIPA manifest |
| --- | --- |
| `2026.12.28.1` | `2026.1228.1` |
| `2026.12.28.2` | `2026.1228.2` |
| `2027.01.05.1` | `2027.105.1` |

Edit only `manifest.json` to set the version. Use that same three-part version on BeatMods. The build generates the DLL's file and product versions from it. The CLR adds a zero revision, so `2026.1228.4` appears as `2026.1228.4.0` in the assembly identity. Tag the release commit with the four-part date shown in the ZIP filename, such as `2026.12.28.4`.

The [BeatMods submission guidelines](https://github.com/Saeraphinx/BadModelSaber/blob/main/mod-approval-guidelines.md) restrict ZIP contents. Each ZIP contains only `Plugins/CustomAvatarExtendedTrackerSupport.dll`. The DLL embeds the MIT license, BSIPA manifest and menu. Each build checks the DLL versions, ZIP contents and packaged DLL hash before replacing the outputs in `dist/`.

## Credits

Built by [Rycia](https://github.com/Rycia) for the PC Beat Saber community. Thanks to the maintainers of Custom Avatars, OpenXR Tracker Profiles, BSIPA, SlimeVR and BSManager. This is an independent extension. The [MIT license](LICENSE) covers this project's code. Game files, avatars, and third-party libraries are excluded.
