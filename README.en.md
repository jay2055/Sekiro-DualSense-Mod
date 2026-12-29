# Sekiro DualSense Mod

Adaptive triggers, footstep feedback, and combat audio haptics for *Sekiro: Shadows Die Twice* on PC with a DualSense controller. Install once and it starts with the game.

This version was developed and tested by jay2055, building on Sonny-lyc's DualSense audio-haptics tool and wanshuai12138's per-channel audio haptics engine.

[Download the latest release (v0.3.9)](https://github.com/jay2055/Sekiro-DualSense-Mod/releases/latest) · [中文](README.md)

## What's new in this project

On top of the upstream audio-haptics project, jay2055 added and tested the following for *Sekiro*:

- **L2 grappling-hook adaptive trigger** — resistance builds up in advance when a grapple point is available, with matching vibration and damping when firing and after the hook connects.
- **R2 prosthetic-tool adaptive trigger** — trigger resistance switches with the currently equipped tool, covering all ten prosthetic tool types and their upgrades, 40 equipment IDs in total.
- **Movement and combat vibration** — footsteps sync with footfall sounds and alternate between the left and right grips, plus dedicated feedback for jumping, stomping on enemies, wall-jumping, and landing.
- **One-click install and restore** — deploy to the game folder through the installer, or restore the original files at any time.

See the credits below for the upstream haptics engine and third-party components.

## Changes in v0.3.9

- The helper retries after an unexpected exit and reconnects after USB interruptions. The device tab shows grip and trigger status separately. If the helper has not started, use **连接扳机** to start it manually.
- Gourds, sugars, Spiritfalls, Divine Confetti, resurrection, lightning and collecting sen now have distinct feedback. Attack haptics are unchanged.
- Use **震动设置** to preview effects and adjust six intensity levels. Combat priority briefly reduces footstep and coin feedback during combat.
- To upgrade, exit the game, extract the entire archive, then select **安装与设备** and **修复 / 更新**. Keep SekiroPreview.dll beside the installer.

## Controller feedback

| Action | Feel |
| --- | --- |
| L2 grappling hook | Resistance builds up when the green grapple point is available, a short vibration on firing, and steady damping while being pulled. |
| R2 prosthetic tool | Resistance is set for the equipped tool before you even start pulling the trigger. Covers the shuriken, firecrackers, flame vent, loaded axe, mist raven, sabimaru, loaded umbrella, divine abduction, loaded spear, and finger whistle — 40 base and upgrade equipment IDs. |
| Movement | Footsteps on stone, ground, wood, and snow sync with the game's footfall sounds and alternate between the left and right grips. Jumping, stomping on enemies, wall-jumping, and landing each have their own feedback. Strength can be adjusted or turned off in the control panel. |
| Combat | Deflections, taking hits, deathblows, and other combat sounds use the original project's per-channel FMOD audio feedback. |

## Requirements

- Windows x64
- Steam version of *Sekiro: Shadows Die Twice*, version 1.06
- A standard DualSense controller connected over USB
- Steam Input enabled for *Sekiro* in Steam

## Installation

1. Quit the game. If you previously used the standalone trigger prototype, close its black window.
2. Extract the release package in full, keeping the `proxy` subfolder next to the installer. Run `DualSenseSfxHaptics.exe`.
3. Select the folder containing `sekiro.exe` and click "安装到游戏" (Install to game). The installer backs up the FMOD engine; if a supported upstream audio-haptics version is already installed, it can be upgraded in place.
4. Connect the controller over USB and launch the game from Steam as usual. The first in-game sound starts the background trigger program; it releases the controller and exits when you quit the game.

To uninstall, quit the game first, then click "卸载 / 还原" (Uninstall / Restore) in the control panel. The optional PS5 button icons have their own install and uninstall buttons.

Footstep and jump strength defaults to 30%. Adjust "脚步与跳跃力度" (Footstep and jump strength) in the control panel and restart the game; set it to 0 to turn it off.

Note: grapple-point detection reads the foreground game window and is calibrated for the default HUD. Changing the HUD color, hiding the HUD, some display modes, HUD replacement mods, or other game versions may affect the pre-loaded trigger resistance or require adaptation.

Under the hood, the game launches `SekiroDualSense.exe` from the same folder when the first sound plays. The background program read-only detects the equipped tools and grapple state from the current save and the foreground game image, and sends USB controller commands through Steam's bundled SDL3.

## Building and verification

On Windows x64, install the Visual Studio 2022 C++ Build Tools (x64 C++, MASM, Windows SDK), CMake, and the .NET 8 SDK, then run:

```
.\build-mod.ps1
```

The packaging script compiles the FMOD proxy, the trigger background program, and the control panel, and outputs `dist/SekiroDualSense-v0.3.9-win-x64.zip`. Regression checks can use your own game's original audio engine and a known upstream proxy as read-only samples; tests build a mock game folder in a temporary directory.

```
.\tests\verify-mod.ps1 -OriginalEngine 'E:\SteamLibrary\steamapps\common\Sekiro\fmodex64_orig.dll'
```

## Credits

- [Sonny-lyc's original project](https://github.com/Sonny-lyc/dualsense-sfx-haptics) provides the audio proxy, control panel, and installation flow. The original project's README declares MIT.
- wanshuai12138's audio engine provides per-channel DSP, haptics shaping, and spatialization.
- Prosthetic-tool equipment and inventory layout reference sekiro-battle-instinct and the sekiro data-structure documentation. Controller output format references SDL's DualSense implementation.
- See the [third-party notes](assets/iconmod/CREDITS.txt) for the authors, sources, and distribution terms of the optional Mod Engine and PS5 icons. *Sekiro: Shadows Die Twice* and its assets belong to their respective owners.

## License

This project is released under the MIT license as declared in the upstream README. See [LICENSE](LICENSE) for the license text and code provenance; optional icon mods and other third-party components remain under their own licenses and distribution terms.
