# UltimaAware
<p align="right">Latest Version: 1.0 | Build: 12302026</p>

---

This is a .NET 10 **Model Context Protocol (MCP) server** built in C# that lets AI coding assistants read, check, and render **Ultima Online (UO)** and **MapCreator** files directly. Instead of guessing what is inside your maps, tiles, art, gumps, animations, sounds, or XML files, the AI can inspect the real data, draw PNG previews, export WAV sounds, and check transition rules safely.

## Historical Tidbit

While building **MapCreator** and the **uoAvox** game engine in C#, I kept running into the same problem. AI coding tools are great at reading C# code, but they are blind to Ultima Online's binary files (`map*.mul`, `statics*.mul`, `art.mul`, `tiledata.mul`, `.uop` archives, and MapCreator transition XMLs). Without real tools, AI models guess tile IDs, mix up land heights, or miss broken transitions.

I first built an earlier MCP server called `vseUOAware` to give AI eyes into those files. It worked so well that I rebuilt it completely from scratch into a cleaner, faster, safer project called **UltimaAware** — wired directly into my shared **AgentRules** gate, stripped of licensed image libraries, upgraded for huge custom maps up to `10,000 x 10,000` tiles, and fixed everywhere the old code had bugs.

<br>

## Screenshots

<img width="1115" height="628" alt="image" src="https://github.com/user-attachments/assets/33a72bdd-88da-4a2c-b6e3-c4bd72feece7" />

<br><br>

---

## Why Use UltimaAware?

- **86 real Ultima Online tools in one server:** Covers maps, statics, water, art, gumps, textures, hues, animations, lights, sounds, Clilocs, multis, fonts, MapCreator XMLs, and C# source checks.

- **Built for huge custom maps:** Handles default UO facets (0 to 5) and custom worlds up to **10,000 x 10,000 tiles** (`1250 x 1250` blocks), including full world-map PNG exports up to `10,002 x 10,002` pixels.

- **Zero paid or licensed image libraries:** Uses a built-in pure-C# PNG writer powered by .NET 10's `ZLibStream` — no `SixLabors.ImageSharp`, no license keys, and 100% owned source code.

- **Never touches your original game files:** All UO readers are read-only, every tool requires full paths, PNG and WAV exports check file extensions so they can never overwrite `.mul` or `.uop` files, and XML writers refuse to write into a folder that is not new or empty.

- **Guarded by AgentRules:** Connects to `AgentRules.Gate` (`AR-2026-01`), so tools stay locked until the AI reads your engineering rules first.

- **Fixes real bugs from older UO readers:** Stops classic animations from reading into the next body's actions, detects 12-byte vs 16-byte `multi.mul` records across the whole index, skips bad control characters when drawing ASCII font text, and exposes ground texture rendering (`RenderTexture`).

---

## How It Works

UltimaAware runs over `stdio` as a local MCP server inside Visual Studio (or any MCP client):

- **Shared Rules Gate (`AgentRules.Gate`):** Before any UltimaAware tool runs, the server checks the live stamp written by **[AgentRules](https://github.com/aasrossi/AgentRules)** in `%LOCALAPPDATA%\AgentRules\rules_read.stamp`. If the rules were not read — or if the server was rebuilt — calls are refused until the AI reads the rules again. 

- **Clean Pure-C# Asset Exports:** Because MCP chat replies are text-only, visual and audio tools save PNG images and WAV files into an organized `uoaExport` folder (or any full `.png` / `.wav` path you give) and return the saved file path.

- **Fast, Bounded Reads:** Uses per-call UOP index caching, block-at-a-time map reading for full world exports, paged `verdata.mul` reads, and strict size caps so damaged or oversized files return a clear error instead of crashing.

---

## Key Features (86 Tools Across 32 Classes)

- **UO Files, TileData & Binary Checks (19 tools):** Browse folders, inspect MUL/IDX/UOP files, read raw binary/hex slices, search and inspect `tiledata.mul` land and item entries, check tile roles (`TileRoles.txt`), and inspect .NET assemblies.

- **Map Reading, Integrity & Water Diagnostics (14 tools):** Read coordinates and regions, draw ASCII map previews, compare maps, check map integrity, inspect statics and placement blocking, find deep and shallow water near shore (with optional CSV export), spot cliffs and sloped tiles missing textures, and diagnose land transitions.

- **Visual Rendering & World Map Export (14 tools):** Read and search `hues.mul`, list client skills, render land and item art (MUL and UOP), render gumps (MUL and UOP), render repeating ground textures (`texmaps.mul`), render `Multimap.rle` and `facet*.mul` overviews, render isometric map regions (`RenderMapRegion`), export top-down radar maps (`ExportMapRegionPng`), and export full client-style shaded world maps (`export_client_world_map`).

- **Animations, Lights, Sounds & Game Text (16 tools):** List animation bodies and actions, render classic and UOP animation frames to PNG, read `animdata.mul`, count and render light masks, search and export `sound.mul` entries to `.wav`, look up and search Cliloc text, search `speech.mul`, read `radarcol.mul`, inspect `multi.mul` house parts, page through `verdata.mul` patches, and list or render `fonts.mul` ASCII text to PNG.

- **MapCreator Transitions, Terrain & Source Analysis (23 tools):** Find missing 3x3 transition keys in `Terrain.bmp`, create new terrain types, audit/create/repair/validate transition XML files, test and rank transition art fits, build 2-way and 3-way transition templates with PNG rule diagrams, edit common XML files, check source bitmaps, compare compile outputs, scan C# source pipelines and impact, and generate C# snippets.

- **Clean Centralized Build Layout:** `Directory.Build.props` sends all build files to `UltimaAware.Build\Debug`, `UltimaAware.Build\Release`, and `UltimaAware.Build\Publish`, with intermediate files under `UltimaAware.Build\obj\` — leaving zero `bin` or `obj` folders inside the source folder.

- **Production Verified:** Built with strict .NET analyzers (`EnableNETAnalyzers`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild`), verified with 0 warnings, 0 errors, 0 vulnerable packages, 416 passing automated tests in both Debug and Release, and a live stdio + `RulesGate` check confirming all 86 unique tools.

---

## Requirements

- **Operating System:** Windows 10 or Windows 11 (64-bit)

- **SDK / Build Tools:** .NET 10 SDK and Visual Studio 2022 (or newer) with the **.NET desktop development** workload installed

- **Companion Repository:** Clone **AgentRules** (`https://github.com/aasrossi/AgentRules`) beside **UltimaAware** in the same parent folder so `UltimaAware.csproj` can resolve `..\..\AgentRules\AgentRules.Gate\AgentRules.Gate.csproj`

---

## How to Build in Visual Studio

### Step 1: Install Visual Studio and .NET 10

1. Download and install **Visual Studio 2022** (or newer — the free **Community** edition works great) along with the **.NET 10 SDK**.

2. In the **Visual Studio Installer**, make sure **.NET desktop development** is checked.

### Step 2: Open the Project

1. Download or clone both **AgentRules** and **UltimaAware** into the same parent folder (for example, `C:\Users\you\Desktop\MCP\AgentRules` and `C:\Users\you\Desktop\MCP\UltimaAware`).

2. Open the **UltimaAware** folder and double-click `UltimaAware.slnx` (or open Visual Studio and go to **File → Open → Project/Solution** and select `UltimaAware.slnx`).

3. Wait a few seconds for Visual Studio to restore NuGet packages (`ModelContextProtocol` and `Microsoft.Extensions.Hosting`).

### Step 3: Build

1. Choose **Debug** or **Release** in the top toolbar.

2. Click **Build → Build Solution** (or press `Ctrl + Shift + B`).

3. Check the **Output** window to confirm `0 failed, 0 warnings`.

4. Your built executable is placed cleanly in `UltimaAware.Build\Debug\UltimaAware.exe` or `UltimaAware.Build\Release\UltimaAware.exe`, with no `bin` or `obj` folders left inside the source folder.

---

### Optional: Publish a Single-File Executable

1. In **Solution Explorer**, right-click the **UltimaAware** project and click **Publish**.

2. Select the included **FolderProfile** and click **Publish**.

3. Visual Studio writes a self-contained single-file `UltimaAware.exe` along with `TileRoles.txt` and `Diagrams\*.png` directly into `UltimaAware.Build\Publish\`.

---

### Build and Publish from the Command Line (Alternative)

Open PowerShell in the repository root and run:

```powershell
dotnet build UltimaAware.slnx -c Release
dotnet publish UltimaAware\UltimaAware.csproj -p:PublishProfile=FolderProfile
```

---

### Registering UltimaAware in Visual Studio

Add this entry inside `"servers"` in your `.mcp.json` file (remember to use double backslashes `\\` in JSON paths):

```json
{
  "servers": {
    "UltimaAware": {
      "type": "stdio",
      "command": "C:\\Users\\aasro\\Desktop\\MCP\\UltimaAware\\UltimaAware.Build\\Publish\\UltimaAware.exe",
      "args": []
    }
  }
}
```

A ready-to-copy template is also saved in `UltimaAware.MCP\UltimaAware.json`. Make sure **AgentRules** is also running in your `.mcp.json` so the AI can unlock the gate with `get_agent_rules`.
