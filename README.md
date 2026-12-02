<p align="center">
  <img src="https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/thunderstore/icon.png?v=1" width="180" alt="TruckArmory Icon" />
</p>

<h1 align="center">TruckArmory</h1>

<p align="center">
  Phasmophobia-style wall weapon and equipment racks inside the R.E.P.O. truck.
</p>

> **Beta Notice:** This is an early beta version. Multiplayer has not been fully tested with friends yet, so if you run into any bugs or sync issues, please open an issue on GitHub.

---

## 📸 Screenshots

| Left Armory Wall | Right Armory Wall |
| :---: | :---: |
| ![Left Armory Wall](https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/assets/screenshots/armory-left.jpg) | ![Right Armory Wall](https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/assets/screenshots/armory-right.jpg) |

| Dual-Wall Truck Corridor | Empty Armory Corridor |
| :---: | :---: |
| ![Dual-Wall Truck Corridor](https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/assets/screenshots/armory-corridor.jpg) | ![Empty Armory Corridor](https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/assets/screenshots/armory-empty.jpg) |

<details>
<summary>Blender 3D Model</summary>

![Blender Pegboard Model](https://raw.githubusercontent.com/moongetsu/REPO-TruckArmory/main/assets/screenshots/blender-model.jpg)

</details>

---

## ✨ Features

- **Dual-Wall Pegboards in the Truck**: Adds 8 clean perforated metal pegboard racks (2x2 on both walls of the truck corridor, 128 slots total) with zero overlap with `TruckStorage` or `TruckCams`.
- **Auto-Organize on Start**: Automatically hangs purchased small and medium weapons, melee gear, drones, orbs, grenades, mines, medkits, and power crystals onto the wall racks in Lobby and Levels. Oversized/large items stay on the truck floor normally.
- **Instant Grab & Return-to-Rack**: Items stay neatly pinned on hooks until anyone grabs them, and snap right back onto empty hooks when released near the pegboard.
- **Clean Wall View**: Automatically hides floating battery/energy bars while items are hanging on the racks, and brings them right back the instant you grab an item.
- **Smart Fill & Overflow Stacking**: Fills all empty slots across all 8 racks first, and cleanly stacks duplicates only if every slot is full.
- **Custom Layout Builder**: Optional `[Hotkeys]` toggle in `REPOConfig` lets you spawn, move, rotate, or remove racks and save your custom layout to `BepInEx/config/truck_armory_layout.json`.

## 📦 Installation

1. Install **BepInExPack** via Thunderstore Mod Manager / r2modman.
2. Install **TruckArmory** (or drop `TruckArmory.dll` into `BepInEx/plugins/`).

## 🛠️ Building from Source

```bash
dotnet build TruckArmory.csproj -c Release
```

## 📄 License

MIT License. See [LICENSE](LICENSE).
