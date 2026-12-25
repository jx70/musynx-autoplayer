# MUSYNX AutoPlayer（同步音律喵赛克自动打歌器）

> English version: [README.en.md](README.en.md)

为 Steam 版《同步音律喵赛克》（MUSYNX，app id **952040**）制作的自动打歌工具。

通过 **BepInEx 注入插件**直接在游戏进程内读取谱面与判定状态、按精确时序注入按键，配合 **Avalonia 桌面 GUI** 实现选曲、一键播放、目标得分控制。

---

## 功能

- **全自动打歌**：支持 4K / 6K，进入谱面即自动开始，可打满连（FC）、全 EX（AP）。
- **满分 125.00%**：动态改写游戏判定偏移（JudgeCompensate），把每个音符的判定距离精确对齐到 0，消除帧粒度误差。
- **目标得分精确控分**：输入任意目标 Sync Rate（110% ~ 125%），把部分单点打成 EXACT 并用 1~2 个「精细音符」连续调节 exAccuracy，命中精度约 ±0.01%。
- **一键播放**：GUI 选曲 → 自动启动游戏 → 切选歌场景 → 按 SongId 跳转谱面 → 开打，全程无需手动操作。
- **离线曲目表**：直接读取游戏目录 `MUSYNX_Data/SongScoreLog.txt`，无需启动游戏即可列出、按键位（4K/6K）与难度（EASY/HARD/IN）筛选、搜索。
- **排行榜上传开关**：可选是否上传自动打出的成绩。
- **游戏内热键**：`F9` 随时开关自动打歌。

---

## 原理简述

判定距离 `d = knockTime − InsertTime`，其中 `knockTime = PlayTicks + JudgeCompensate`（见 `AddButton`）。插件在按键那一帧把 `JudgeCompensate` 动态改写为 `InsertTime + 目标距离 − PlayTicks`，使 `d` 精确等于目标值：

- `d = 0` → 完美 EX（满分路径）
- `d = 60ms` → EXACT（降分、只损失 exAccuracy）

最终 Sync Rate 由游戏结算：

```
min(baseAccuracy/num, 1) + min(exAccuracy/num, 0.15) + min(maxCombo/totalCombo/10, 0.1)
```

更完整的公式拆解与术语见 [`GLOSSARY.md`](GLOSSARY.md)，架构取舍见 [`docs/adr/`](docs/adr/)。

---

## 目录结构

```
src/
  MusynxAutoPlayer/          BepInEx 插件（C#，net471）
  MusynxLauncher/            GUI 启动器（Avalonia 11，net8.0）
  MusynxAutoPlayer.Tests/    调度核心纯逻辑测试
docs/adr/                    架构决策记录
GLOSSARY.md                  领域术语与得分公式
build.ps1                    一键构建脚本
```

---

## 一键安装（推荐，Windows）

下载 Release 里的 **`MUSYNX-AutoPlayer-Setup.exe`**，双击运行：

1. 浏览选择游戏目录（默认为空，需手动选择）。
2. 选 GUI 安装位置（默认 `C:\Program Files (x86)\MUSYNX AutoPlayer\`，可浏览改到别处；不能选在游戏目录内部）。
3. 点「一键安装」——自动完成三件事：
   - 装 **BepInEx 5.4.22** 到游戏目录（`winhttp.dll` + `doorstop_config.ini` + `BepInEx\core\`）
   - 装 **MusynxAutoPlayer.dll** 到 `BepInEx\plugins\`
   - 装 **GUI 启动器**到所选目录，并在桌面建快捷方式（安装器会请求管理员权限以写入 Program Files）
4. 完成后可从桌面快捷方式启动 GUI，按下方流程选歌开打。

安装器会自动关闭正在运行的游戏进程；安装前请保存好游戏内进度。

---

## 构建

### 依赖

- **.NET SDK 8.0**（编译 GUI 与测试）
- **MUSYNX 游戏本体**（插件编译时引用其 `Assembly-CSharp.dll` / `UnityEngine*.dll`）
- **BepInEx 5.4.22.0**（部署到游戏目录；注意 **5.4.23.x 在 Unity 2017 上会卡在 Preloader**，务必用 5.4.22）

### 步骤

1. 确认游戏已安装并部署 BepInEx 5.4.22（`BepInEx/core/` 下应有 `BepInEx.dll`、`0Harmony.dll`）。
2. 运行一键构建：

```powershell
.\build.ps1 -GameDir "E:\SteamLibrary\steamapps\common\MUSYNX"
```

脚本依次执行：调度核心测试 → 编译插件（net471）→ 编译 GUI（net8.0）→ 把插件部署到 `BepInEx\plugins\`。

> 若脚本找不到 `tools\dotnet-sdk\dotnet.exe`，会回退到 PATH 中的 `dotnet`。

---

## 使用

1. 启动 `bin\MusynxLauncher\MusynxLauncher.exe`。
2. （可选）在「游戏目录」填写并保存 MUSYNX 路径。
3. 点「载入曲目表」，用键位/难度筛选 + 搜索选中一首歌。
4. 在「目标得分 (%)」填目标 Sync Rate（0 = 不限，全 EX / 满分）。
5. 点「开始打所选」——自动启动游戏、进选歌场景、跳转谱面、开始打。

游戏内按 `F9` 可随时切换自动打歌；插件配置在 `BepInEx\config\musynx.autoplayer.cfg`。

---

## 注意事项

- 本工具注入游戏进程、可能影响排行榜公平性，请仅在单机/自用场景使用，勿用于破坏他人游戏体验。
- 成绩是否上传排行榜由 GUI 开关控制（默认关闭上传）。
- 仅适用于 Steam 版《同步音律喵赛克》（MUSYNX，app id 952040），不保证兼容其他版本或平台。

---

## License

MIT
