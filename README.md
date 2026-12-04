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

- **Build Finder & Archetype Planner:**
  - Screens 400+ active skills (attacks, spells, minions, multi-totem/ballista/trap/mine proxies, Cast on Crit, Arcanist Brand, Blade Blast, Hexblast Mines, Warcry Slams, and item/tree-granted skills like Starcaller/Starfall, Death's Oath, Whispering Ice, and Relic of the Pact) against live `poe.ninja` prices using coherent native PoB **Full DPS** with per-skill breakdowns.
  - Solves connected Lv90–95 passive trees across all standard ascendancies plus PoE 3.30 Scion **Reliquarian** & **Luminary** (up to 110 passive points + 8 Ascendancy points), auras, utility flasks, anoints, and baseline rare resists/attributes, then exports a ready-to-import Path of Building code in one click.
  - Pin any Unique, up to 3 Active Skills (multi-skill Full DPS builds), Ascendancy, or Keystone to draft around a specific core, filter live by DPS/eHP/Max-Hit floors and **Immunities** (`Freeze`, `Shock`, `Ignite`, `Stun`, `Corrupted Blood`, `Bleed`, `Poison`, `100% Suppress`) with instant constrained Pareto frontier updates and 1-click **Re-Draft for Filters**, and compare builds across **All-Rounder**, **Chill Mapper**, **Boss Rusher**, **Tanky**, and **Scaling** views.
- **Optimize Existing Character:**
  - Import your build via `pobb.in` link, Path of Building export code, or raw PoB XML.
  - Lock or unlock any of your 10 equipped gear slots, main active skill gem (including Transfigured variants), support gems, amulet anoint, passive tree (with a Regret Orb budget), and utility links.
  - Inspect instant **Before → After** telemetry (`DPS`, `eHP`, `Phys/Ele Max Hit`, `Min Ele Res`, `Unreserved Mana`), review structured gear/gem/tree diffs in the **Live Character Diff** pane, copy a plain-text **Shopping & Respec List**, or export the upgraded build straight back to Path of Building.
- **Headless PoB Calculations & Honesty Guardrails:**
  - Bundles Path of Building Community 3.30's Lua calculation scripts and LuaJIT runtime (`lua51.dll`) in-process across a background worker pool — no separate PoB app is launched.
  - Dynamically generates its optimization mathematics from PoB's exported modifier IR and live `poe.ninja` prices using a game-agnostic **Dynamic Functor Engine** (zero hardcoded PoE entities in `Core/Algebra/`): 2-hop categorical reachability closure for indirect enablers, IDF-weighted spectral bilinear synergy cliques, cotangent-pullback Cluster Jewel ranking, Smooth-Min Augmented Lagrangian feasibility barriers (zero flat unique-slot tax on feasible builds), physics-driven Action-Flow Operad uptime, and Legendre–Fenchel multi-λ shadow-price frontier search.
  - Verifies finalists, leave-one-out pruning, and character upgrades through the bundled headless PoB Lua engine.
  - Enforces physical socket/link limits (including item-granted skill slots and legal stage limits for reservation channelling skills), positive unreserved mana (auto-trimming auras so skills can be cast), and unticked Guard skills for honest one-shot Max Hit numbers, while penalizing and flagging mana/life/ES sustain gaps, thin recovery, and uncapped resistances.
- **Game-Safe Performance & Offline Caching:**
  - Automatically scales worker count to your CPU and RAM (`Auto`, `Quiet`, and `Max Speed` profiles), detects hybrid P+E CPUs, and yields automatically via Windows 11 EcoQoS (lowest thread priority on Windows 10) whenever Path of Exile or another fullscreen app is active.
  - Caches headless PoB evaluations and `poe.ninja` price snapshots locally in `%LOCALAPPDATA%\PoEDrafter` (polite rate-limited refresh with 45-minute cooldown).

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
