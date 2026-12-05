# PoE Drafter

**PoE Drafter** is an open-source Windows desktop app for **Path of Exile** that drafts complete builds and finds cost-effective upgrades for your existing characters — calculated using bundled headless **Path of Building Community 3.30** Lua scripts (via LuaJIT) and live **`poe.ninja`** league prices.

No separate Path of Building installation, account login, or cloud API keys required.

![PoE Drafter — Build Finder Demo](docs/demo.gif)

## Download

Grab the latest Windows Installer or Portable ZIP from **[Releases](https://github.com/poe-drafter/poe-drafter/releases/latest)**:

- **Windows Installer (`PoE-Drafter-Installer-x.y.z.exe`):** Per-user install (no admin required) with optional Start Menu / Desktop shortcuts and clean uninstaller.
- **Portable ZIP (`PoE-Drafter-Portable-x.y.z.zip`):** Extract anywhere and run `PoEDrafter.exe`.

> **Windows SmartScreen note:** Release binaries are currently unsigned. If Windows shows *"Windows protected your PC"*, click **More info → Run anyway** (or build from source below).

## Features

- **Build Finder:**
  - Compares active skills (attacks, spells, minions, totems, traps, mines, brands, triggers, and item-granted skills) against live `poe.ninja` league prices using Path of Building Full DPS.
  - Drafts complete Lv90–95 character setups including Ascendancy, passive tree, auras, flasks, anoints, support links, and unique gear, with one-click Path of Building export.
  - Pin any Unique, Ascendancy, Keystone, or up to 3 Active Skills to draft around a specific idea.
  - Filter results by cost, DPS, eHP, Max Hit, resistances, and immunities (Freeze, Shock, Ignite, Stun, Corrupted Blood, Bleed, Poison, 100% Spell Suppression), or re-draft specifically for your active filters.
  - Sort and plot builds by All-Rounder, Chill Mapper, Boss Rusher, Tanky, or Scaling views.
- **Character Upgrade Optimizer:**
  - Import an existing build from a `pobb.in` link, Path of Building export code, or XML.
  - Lock or unlock individual gear slots, main skill gems (including Transfigured gems), support gems, amulet anoints, passive tree changes (within a Regret Orb budget), and utility setups.
  - Preview Before → After changes to Full DPS, eHP, Phys/Ele Max Hit, Elemental Resistances, and Unreserved Mana, inspect exact gear/gem/tree diffs, copy a shopping & respec list, and export the updated build back to Path of Building.
- **Built-In PoB Calculations & Safeguards:**
  - Runs Path of Building Community 3.30's Lua calculation scripts locally via LuaJIT — no separate Path of Building installation is required.
  - Checks socket/link limits, mana reservation, attribute requirements, resistance caps, and recovery/sustain, with Guard skills kept unticked for Max Hit checks.
- **Local Caching & Background-Friendly Performance:**
  - Adjusts worker count to your CPU and RAM (`Auto`, `Quiet`, and `Max Speed` modes) and lowers thread priority automatically while Path of Exile or another fullscreen app is in focus.
  - Stores cached evaluations and `poe.ninja` price snapshots locally in `%LOCALAPPDATA%\PoEDrafter` (45-minute price refresh cooldown).

## Building from Source

### Prerequisites
- **.NET 8 SDK** (`win-x64`)
- **Inno Setup 6** *(optional, only needed to compile the Windows Installer)*
- **Path of Building Community 3.30** files (`src/` and the Windows `runtime/` DLLs such as `lua51.dll`, `lua-utf8.dll`, `zlib1.dll`, `lzip.dll`, `re2.dll`, and `runtime/lua/` from a PoB Community portable Windows release) placed at `data/pob-repo`

### Commands

```powershell
# Run the Release test suite
dotnet test tests/PoESlotOptimizer.Tests/PoESlotOptimizer.Tests.csproj -c Release

# Launch PoE Drafter in development
dotnet run --project src/PoESlotOptimizer.App/PoESlotOptimizer.App.csproj

# Package Windows Installer (.exe) and Portable ZIP
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1
```

## Acknowledgements

- **[Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding)** (MIT) — headless Lua calculation scripts, skill/item data, and passive tree.
- **[poe.ninja](https://poe.ninja)** — Path of Exile league economy pricing data.
- **[Avalonia UI](https://avaloniaui.net)** & **[ScottPlot](https://scottplot.net)** — desktop UI and interactive plotting.

*Path of Exile is a registered trademark of Grinding Gear Games. PoE Drafter is an unofficial open-source fan tool licensed under the [MIT License](LICENSE).*
