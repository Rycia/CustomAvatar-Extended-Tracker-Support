# CustomAvatar Extended Tracker Support

[![Download](https://img.shields.io/github/v/release/Rycia/CustomAvatar-Extended-Tracker-Support?label=Download&color=167c68)](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases/latest)
![Beat Saber](https://img.shields.io/badge/Beat_Saber-PC_1.43.0-2266bb)
![Custom Avatars](https://img.shields.io/badge/Custom_Avatars-5.4.13-7046ab)
[![License](https://img.shields.io/badge/license-MIT-444)](LICENSE)

Give your Beat Saber avatar more of your real movement. Guide its elbows and knees with tracker positions and turn its chest with your torso. Use whichever extra trackers you have, from one to all five.

**[Download the mod](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases/latest)** · [Install with BSManager](#install-with-bsmanager) · [Calibration](#calibration) · [Report a problem](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/issues/new)

This community BSIPA plugin extends [Custom Avatars](https://github.com/nicoco007/BeatSaberCustomAvatars). It works with the active player's compatible VRIK avatar without requiring an avatar rebuild, specific bone names, or Dynamic Bones.

## Choose your trackers

With a headset, two controllers, waist and both feet as the usual six points, these are a few possible combinations.

| Points | Extra roles | What changes |
| --- | --- | --- |
| 6 | None | Custom Avatars keeps its normal goals |
| 7 | Chest | Your torso can turn independently of your head |
| 8 | Both elbows | Your arm bend follows your elbows |
| 9 | Chest and both knees | Torso direction and knee bend follow your movement |
| 10 | Both elbows and both knees | All four limb bends follow your movement |
| 11 | Chest, both elbows and both knees | All five extra inputs are active |

Each side works independently. A single left elbow tracker can be your seventh point. The plugin never fills a missing role with a different tracker. If a signal drops, the affected goal fades back to the avatar's previous setting.

## Install with BSManager

1. Select your **PC Beat Saber 1.43.0** instance. Install BSIPA, [Custom Avatars 5.4.13](https://github.com/nicoco007/BeatSaberCustomAvatars/releases), and its dependencies, including FinalIK and OpenXR Tracker Profiles. Run the modded game once, then close it.
2. On the [latest release](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/releases/latest), download the ZIP beginning with `CustomAvatarExtendedTrackerSupport-`. GitHub's **Source code** downloads do not contain the DLL.
3. [Drag the release ZIP onto the Mods tab](https://github.com/Zagrios/bs-manager/wiki/install-mods-on-your-version) for that instance. For manual installation, extract it into the game folder containing `Beat Saber.exe`.
4. Check that `Plugins/CustomAvatarExtendedTrackerSupport.dll` exists. Remove any earlier `Sombre11.dll` prototype from that instance before launching.

The ZIP is for manual import. Availability in a mod manager's searchable catalog is separate. To uninstall, close the game and remove `Plugins/CustomAvatarExtendedTrackerSupport.dll`.

## Calibration

**Use the existing Custom Avatars Calibrate button.** There is no second menu or extra key to press.

1. In your tracking software, enable only the roles you use. For SlimeVR, check SteamVR tracker sharing, then confirm the matching roles under SteamVR's **Manage Trackers**. Use SteamVR as the active OpenXR runtime for this setup.
2. Perform your usual tracker reset. Select your avatar and calibrate normally in Custom Avatars.
3. Face forward with your torso and head aligned as tracking starts or resumes. This is the neutral reference for chest rotation. If it looks off, repeat the normal calibration in that pose.

Custom Avatars owns the tracking space, avatar scale, and standard calibration. The extension releases its goals while Custom Avatars pauses IK, then reads the calibrated tracking space when IK resumes. Elbows and knees use positions directly. Only a tracked chest with valid rotation and a chest bone gets a neutral direction. That reference is temporary and is sampled again when the avatar is reattached.

## Compatibility and limits

- Requires a Custom Avatars VRIK rig with the relevant bones. A missing chest bone skips chest control without disabling the limbs. Static avatars and rigs without AvatarIK cannot use these goals.
- Elbows and knees guide the direction of the joint bend. Bone lengths and the other IK targets still constrain the final pose. Chest tracking controls facing direction, without independent torso translation or roll.
- Uses OpenXR tracker roles exposed through OpenXR Tracker Profiles. A stream that only sends OSC or VMC data needs a separate way to expose those devices to OpenXR.
- This is an early release for Beat Saber 1.43.0. Unity solver tests covered all 32 role combinations, loss of tracking, restoration of existing goals, and a rig without a chest reference. Motion tests exercised two full-body rigs. The public build still needs in-headset validation.

## Troubleshooting

Search your instance's `Logs/_latest.log` for `[ExtendedTrackers]`. **Attached to** identifies the avatar. **Active extra roles** lists the inputs currently accepted by the plugin. The list updates on changes. For a ten-point setup without chest, expect `LeftElbow, RightElbow, LeftKnee, RightKnee`.

- **No attachment** — Check that Custom Avatars has loaded a full-body avatar, calibration has finished, and BSIPA loaded the extension.
- **Missing role** — Check tracker assignment, tracking status, and the corresponding avatar bone. Restart the game after changing SteamVR assignments.
- **Unexpected role** — Check virtual trackers published by your driver. The plugin can only see what OpenXR reports as assigned and tracked.

For [bug reports](https://github.com/Rycia/CustomAvatar-Extended-Tracker-Support/issues/new), include game and mod versions, tracker software, expected roles, and the relevant log lines. Remove personal information before posting.

## Build and test

With a .NET SDK and PowerShell 7 installed, run this from a checkout with access to a modded game instance.

```powershell
./build.ps1 -GamePath 'D:\Games\Beat Saber'
```

The script reads the instance's managed references and FinalIK, then writes the DLL and release ZIP under `dist/`. It does not install anything. For the solver checks, place `src/ExtraGoals.cs` and `tests/RoleTests.cs` in a Unity 2021.3 editor test project with FinalIK installed and run `-executeMethod RoleTests.Run` in batch mode.

## Release numbering

GitHub tags and ZIP filenames use `YYYY.MM.DD.build`. Start at build 1 each day and increment it for every additional release that day. Use the same date and build for the three-part BSIPA version in `manifest.json`, combining the month and two-digit day into a single number without leading zeros.

| GitHub tag | BSIPA manifest |
| --- | --- |
| `2026.12.28.1` | `2026.1228.1` |
| `2026.12.28.2` | `2026.1228.2` |
| `2027.01.05.1` | `2027.105.1` |

The build script validates the date and derives the ZIP version from the manifest. Tag the release commit with the four-part version shown in the ZIP filename.

## Credits

Built by [Rycia](https://github.com/Rycia) for the PC Beat Saber community. Thanks to the maintainers of Custom Avatars, OpenXR Tracker Profiles, BSIPA, SlimeVR and BSManager. This is an independent extension. The [MIT license](LICENSE) covers this project's code. Game files, avatars, and third-party libraries are excluded.
