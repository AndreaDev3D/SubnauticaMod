# AD3D Habitat Solution

A mod that gives the player more to build a home with, for Subnautica first and Below Zero later. It has three parts:

| Part | What it adds |
| --- | --- |
| **Furniture** | Things to live with inside a base. First: chair, table, bed, fridge, kitchen, water desalinator. Later: more seating, beds and tables, a bathroom, a medical station, a laboratory and the items from the old Habitat Solution. |
| **Structural pieces** | Steps, platforms, doors and similar. |
| **Modular base system** | A new way to build a base: modular pieces that merge into one customisable habitat, separate from the game's own base building. |

**Status (2026-11-21): planning.** Nothing of the new mod is built yet. Subnautica comes first; Below Zero follows later. The detailed plan is kept locally for now and is not part of the repository.

## What is in this folder today

The folder holds the **old Habitat Solution** from the QModManager / SMLHelper era (2020 to 2024). It does not build with the current toolchain and is not in the solution.

| Old item | File | Notes |
| --- | --- | --- |
| Habitat foundation, habitat test, habitat bubble | `BO/Base/HabitatFoundation.cs`, `HabitatTest.cs`, `BO/InGame/HabitatBubble.cs` | Early experiments with a custom habitat. Mostly commented out. |
| Alterra vending machine | `BO/Base/AlterraVendingMachine.cs`, `BO/InGame/VendingMachine*.cs` | The largest piece of old code. |
| Auto breeder tank | `BO/Base/AutoBreederTank.cs` | |
| Jukebox | `BO/Base/JuckBox.cs`, `BO/InGame/JuckBoxAudioSystem.cs` | Below Zero has its own jukebox; Subnautica has none. |
| Nutrient bar, storable item, blade, Sea Crosser | `BO/Base/FoodableItem.cs`, `StoragebaleItem.cs`, `AdamantioBlade.cs`, `SeaCrosser.cs` | Not habitat items. |

The old Unity assets are in `DeepEngineMod/Assets/Habitat Solution` (AutoBreederTank, FoodSolution, HabitatFoundation, HabitatTest, JukeBox, SeaCrosser), with `AlterraMiniFridge` and `AlterraVendingMachine` next to it.

The old code stays here as reference and is not compiled by the new project. Its vending machine, auto breeder tank and jukebox are planned to return later, rewritten on the current toolchain.

## How it fits the repo

Habitat Solution will be built like the other AD3D mods: a BepInEx plugin on Nautilus with its models in a Unity asset bundle, for Subnautica first and Below Zero later. It is not in the release workflow, so nothing here ships until it is added on purpose.
