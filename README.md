# IAmCat-RocketLauncherMod

An unofficial MelonLoader mod for **I Am Cat** that adds a rocket launcher, explosive projectiles, ragdoll blasts, and TF2-style player rocket jumping.

This public release uses built-in primitive fallback models by default and does **not** include any third-party Asset Store assets.

## Features

- Equip and unequip a rocket launcher
- Fire explosive projectiles
- Blast NPCs and physics objects
- Protect the local player from ragdoll blast
- TF2-style player rocket jump
- Built-in primitive fallback launcher model
- Built-in fallback projectile model
- Optional custom AssetBundle model loading
- Explosion VFX and optional audio clip loading from AssetBundle

## Requirements

- I Am Cat PC version
- MelonLoader 0.7.x
- Windows
- VR controller input

## Installation

1. Install MelonLoader for I Am Cat.
2. Download `IAmCat-RocketLauncherMod-v1.0.0.zip` from the Releases page.
3. Extract the zip.
4. Copy `Mods/IAmCatRocketLauncherMod.dll` into your I Am Cat `Mods` folder.
5. Start the game.

## Default Controls

- Right B / Secondary Button: Equip or unequip the rocket launcher
- Right Trigger: Fire rocket

## AssetBundle Notice

This public release does **not** include third-party Asset Store assets.

By default, the mod uses simple built-in primitive fallback models for the launcher and projectile.

If you want to use your own rocket launcher model, create your own AssetBundle and place it here:

```txt
I Am Cat/UserData/RocketLauncherMod/rocketlauncher_assets.bundle
```

The mod will try to load custom assets from the bundle. If the bundle or prefabs are missing, it will continue using the built-in primitive fallback models.

Recommended custom AssetBundle contents:

```txt
assets/rocketlauncher/prefabs/rocketlauncher.prefab
assets/rocketlauncher/prefabs/missile.prefab
```

The launcher prefab may include a child object named:

```txt
Muzzle
```

If `Muzzle` is missing, the mod will create a fallback muzzle point automatically.

Optional audio clips can also be included in the AssetBundle. File names containing words like `fire`, `launch`, `shot`, `explosion`, `explode`, or `boom` may be detected by the mod.

## What is not included

This repository and release do not include:

- I Am Cat game files
- Extracted game assets
- Decompiled game source code
- Unity Asset Store assets
- Third-party FBX/model/texture/audio files
- MelonLoader itself

Only the mod source code and the built mod DLL are provided.

## Notes

This is an unofficial mod.

Use at your own risk.

Game updates may break the mod if object names, physics behavior, or internal scene structures change.

## License

This project is licensed under the MIT License. See [LICENSE](LICENSE) for details.
