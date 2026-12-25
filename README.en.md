# MUSYNX AutoPlayer

An auto-play tool for the Steam version of *MUSYNX* (同步音律喵赛克, app id **952040**).

It uses a **BepInEx injection plugin** to read chart and judgement state inside the game process and inject keystrokes at precise timing, paired with an **Avalonia desktop GUI** for song selection, one-click play, and target-score control.

---

## Features

- **Full auto-play**: supports 4K / 6K; starts automatically when entering a chart, and can achieve Full Combo and All-Perfect (all-EX).
- **Max score (125.00%)**: dynamically rewrites the game's judgement offset (`JudgeCompensate`) so every note's judgement distance is aligned to exactly 0, eliminating frame-granularity error.
- **Precise target score**: enter any target Sync Rate (110% ~ 125%); the tool turns some taps into EXACT and uses 1–2 "fine notes" to continuously adjust `exAccuracy`, hitting the target within ~±0.01%.
- **One-click play**: select a song in the GUI → auto-launch the game → switch to the song-select scene → jump to the chart by SongId → start playing, all without manual input.
- **Offline song list**: reads `MUSYNX_Data/SongScoreLog.txt` directly from the game folder — browse, filter by key mode (4K/6K) and difficulty (EASY/HARD/IN), and search without launching the game.
- **Leaderboard upload toggle**: choose whether auto-played scores are uploaded.
- **In-game hotkey**: `F9` toggles auto-play at any time.

---

## How it works

The judgement distance is `d = knockTime − InsertTime`, where `knockTime = PlayTicks + JudgeCompensate` (see `AddButton`). On the frame of a keypress, the plugin rewrites `JudgeCompensate` to `InsertTime + targetDistance − PlayTicks`, making `d` exactly equal the target:

- `d = 0` → perfect EX (max-score path)
- `d = 60ms` → EXACT (score lowering; only loses `exAccuracy`)

The final Sync Rate is computed by the game:

```
min(baseAccuracy/num, 1) + min(exAccuracy/num, 0.15) + min(maxCombo/totalCombo/10, 0.1)
```

See [`GLOSSARY.md`](GLOSSARY.md) for the full formula breakdown and terminology, and [`docs/adr/`](docs/adr/) for the architecture decisions.

---

## Directory structure

```
src/
  MusynxAutoPlayer/          BepInEx plugin (C#, net471)
  MusynxLauncher/            GUI launcher (Avalonia 11, net8.0)
  MusynxAutoPlayer.Tests/    pure-logic tests for the scheduling core
docs/adr/                    architecture decision records
GLOSSARY.md                  domain glossary and scoring formula
build.ps1                    one-click build script
```

---

## One-click install (recommended, Windows)

Download **`MUSYNX-AutoPlayer-Setup.exe`** from the Release and run it:

1. Browse for the game directory (empty by default; you must pick it manually).
2. Pick the GUI install location (defaults to `C:\Program Files (x86)\MUSYNX AutoPlayer\`; you can browse elsewhere — it must be outside the game folder).
3. Click "一键安装" (Install) — it automatically:
   - Installs **BepInEx 5.4.22** into the game folder (`winhttp.dll` + `doorstop_config.ini` + `BepInEx\core\`)
   - Installs **MusynxAutoPlayer.dll** into `BepInEx\plugins\`
   - Installs the **GUI launcher** into the chosen folder and creates a desktop shortcut (the installer requests admin rights to write to Program Files)
4. Launch the GUI from the desktop shortcut and follow the usage steps below.

The installer closes any running game process; save in-game progress first.

---

## Build

### Prerequisites

- **.NET SDK 8.0** (to build the GUI and run tests)
- **MUSYNX game files** (the plugin build references `Assembly-CSharp.dll` / `UnityEngine*.dll`)
- **BepInEx 5.4.22.0** deployed into the game folder (**5.4.23.x hangs in the Preloader on Unity 2017 — use 5.4.22**)

### Steps

1. Make sure the game is installed and BepInEx 5.4.22 is deployed (`BepInEx/core/` should contain `BepInEx.dll` and `0Harmony.dll`).
2. Run the one-click build:

```powershell
.\build.ps1 -GameDir "E:\SteamLibrary\steamapps\common\MUSYNX"
```

The script runs: scheduling-core tests → build plugin (net471) → build GUI (net8.0) → deploy the plugin to `BepInEx\plugins\`.

> If `tools\dotnet-sdk\dotnet.exe` is missing, it falls back to `dotnet` on PATH.

---

## Usage

1. Launch `bin\MusynxLauncher\MusynxLauncher.exe`.
2. (Optional) Set and save the MUSYNX path under "游戏目录".
3. Click "载入曲目表" (Load song list), filter by key mode / difficulty, and pick a song.
4. Set a target Sync Rate under "目标得分 (%)" (0 = unlimited / all-EX / max score).
5. Click "开始打所选" (Play selected) — it auto-launches the game, enters the select scene, jumps to the chart, and starts playing.

Press `F9` in-game to toggle auto-play. Plugin config lives at `BepInEx\config\musynx.autoplayer.cfg`.

---

## Notes

- This tool injects into the game process and may affect leaderboard fairness; use it locally / for personal use only.
- Score upload is controlled by the GUI toggle (off by default).
- Built for the Steam version of *MUSYNX* (app id 952040); other versions/platforms are not guaranteed to work.

---

## License

MIT
