# PoE Drafter

**PoE Drafter** is an open-source Windows desktop app for **Path of Exile** that drafts complete builds and finds cost-effective upgrades for your existing characters — evaluated directly inside **Path of Building Community 3.30** using live **`poe.ninja`** league prices.

No separate Path of Building installation, account login, or cloud API keys required.

![PoE Drafter — Build Finder](docs/screenshot-build-finder.png)

## Download

Grab the latest Windows Installer or Portable ZIP from **[Releases](https://github.com/poe-drafter/poe-drafter/releases/latest)**:

- **Windows Installer (`PoE-Drafter-Installer-x.y.z.exe`):** Per-user install (no admin required) with optional Start Menu / Desktop shortcuts and clean uninstaller.
- **Portable ZIP (`PoE-Drafter-Portable-x.y.z.zip`):** Extract anywhere and run `PoEDrafter.exe`.

> **Windows SmartScreen note:** Release binaries are currently unsigned. If Windows shows *"Windows protected your PC"*, click **More info → Run anyway** (or build from source below).

## Features

- **Build Finder & Archetype Planner:**
  - Screens playable skills, supports, unique items, and multi-skill combos (Cast on Crit, Arcanist Brand, Blade Blast, Mines/Traps/Totems, Warcry Slams, item-granted skills like Death's Oath and Whispering Ice) against live `poe.ninja` prices.
  - Solves connected Lv90 passive trees (110 passive points + 8 Ascendancy points), auras, utility flasks, anoints, and baseline rare resists/attributes, then exports a ready-to-import Path of Building code in one click.
  - Pin any Unique, Skill, Ascendancy, or Keystone to draft around a specific core, and compare builds across **All-Rounder**, **Chill Mapper**, **Boss Rusher**, **Tanky**, and **Scaling** views.
- **Optimize Existing Character:**
  - Import your build via `pobb.in` link, Path of Building export code, or XML.
  - Lock or unlock individual gear slots, your main active skill gem (including Transfigured variants), support gems, amulet anoint, passive tree (with a Regret Orb budget), and utility links.
  - Inspect instant **Before → After** telemetry (`DPS`, `eHP`, `Phys/Ele Max Hit`, `Min Ele Res`, `Unreserved Mana`), review structured gear/gem/tree diffs in the **Live Character Diff** pane, copy a plain-text **Shopping & Respec List**, or export the upgraded build straight back to Path of Building.
- **Honest PoB Calculations:**
  - Runs Path of Building Community 3.30 in-process across a background LuaJIT worker pool.
  - Enforces physical socket/link limits, mana/life/ES sustain, attribute requirements, and unticked Guard skills so one-shot Max Hit numbers stay honest.
- **Game-Safe Performance & Offline Caching:**
  - Automatically scales worker count to your CPU and RAM (`Auto`, `Quiet`, and `Max Speed` profiles), detects hybrid P+E CPUs, and yields automatically via Windows EcoQoS whenever Path of Exile or another fullscreen app is active.
  - Caches PoB evaluations and `poe.ninja` price snapshots locally in `%LOCALAPPDATA%\PoEDrafter` (polite rate-limited refresh with 45-minute cooldown).

## Building from Source

### Prerequisites
- **.NET 8 SDK** (`win-x64`)
- **Inno Setup 6** *(optional, only needed to compile the Windows Installer)*
- Local clone of [Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding) at `data/pob-repo`

### Commands

```powershell
# Run the Release test suite
dotnet test tests/PoESlotOptimizer.Tests/PoESlotOptimizer.Tests.csproj -c Release

# Launch PoE Drafter in development
dotnet run --project src/PoESlotOptimizer.App/PoESlotOptimizer.App.csproj

# Package Windows Installer (.exe) and Portable ZIP
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Version 0.36.0
```

## Acknowledgements

- **[Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding)** (MIT) — headless calculation engine, skill/item data, and passive tree.
- **[poe.ninja](https://poe.ninja)** — Path of Exile league economy pricing data.
- **[Avalonia UI](https://avaloniaui.net)** & **[ScottPlot](https://scottplot.net)** — desktop UI and interactive plotting.

*Path of Exile is a registered trademark of Grinding Gear Games. PoE Drafter is an unofficial open-source fan tool licensed under the [MIT License](LICENSE).*
