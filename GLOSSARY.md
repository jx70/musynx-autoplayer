# GLOSSARY

本项目的领域术语表。只收录已确定的概念，不含实现细节。

## 游戏域

- **同步音律喵赛克 / MUSYNX**：目标音游。本项目特指 Steam 旧版（app id 952040）。
- **键位模式（4K / 6K）**：下落式轨道的按键数量，4 键或 6 键。本项目两者都要支持。
- **音符（note）**：谱面中可击打的最小单位，分两类：
  - **单点（tap）**：按一下即可。
  - **长按（hold）**：需按住并持续到结尾。
- **轨道（lane）**：音符下落所属的纵向通道，对应一个按键。
- **判定（judgement）**：对单次击打的评价档位（如 Perfect / Good），由判定窗口（毫秒）决定。
- **Sync Rate**：游戏内的成绩指标（同步率），相当于传统音游的分数。公式 `min(baseAccuracy/num,1) + min(exAccuracy/num,0.15) + min(maxCombo/totalCombo/10,0.1)`，满分 125.00%。判定距离 `d = knockTime − InsertTime`（knockTime = PlayTicks + JudgeCompensate）；每个 EX 音符 baseAccuracy+1、exAccuracy+0.05+0.1·(1−|d|/450000)（|d|=0 时取满 0.15），EXACT 只 baseAccuracy+1、不加 exAccuracy。因此满分 = 全 EX 且每个 |d|=0 且 FC。
- **难度档位**：每首谱面的档位，EZ / HD / IN。
- **键音（KEY Sound）**：本作特色，每次有效击打触发一个按键音。

## 工具域

- **代打 / 自动打歌（autoplay）**：本项目的目标——软件代替玩家自动完成曲目并尽量拿高分。
- **注入式插件**：加载进游戏进程内、直接读取游戏状态并操作的插件（本项目选定的落地形态）。
- **黑盒外挂**：抓屏 + 图像识别音符 + 按键注入的路线（本项目弃用）。
- **选谱（song select）**：在 GUI 启动器里选择要打的谱面，随后跳转进游戏并开始自动打。
- **离线曲目表（offline song list）**：GUI 直接读取游戏目录 `MUSYNX_Data/SongScoreLog.txt`（明文 CSV）得到的曲目清单，无需启动游戏即可列曲目、搜索、选取。
- **曲目标识（SongId）**：一首谱面的唯一编号，末两位编码键位与难度（01/02/03=4K easy/hard/in，11/12/13=6K easy/hard/in）。是跳转时的匹配键。
- **一键播放（one-click play）**：GUI 点「开始打所选」后，自动启动游戏 → 插件自动切到选歌场景 → 按 SongId 跳转谱面 → 自动开打。
- **打歌引擎（autoplay engine）**：插件内按谱面时钟决定何时按哪个轨道的部分。
- **AutoMock**：游戏自带的调试用自动打谱开关。正式版中为空操作，本项目不使用。
- **正规输入通道**：玩家真实按键所走的路径（`AddButton`），带键音与判定补偿，成绩正常结算。
- **判定偏移（JudgeCompensate）**：游戏判定用 `knockTime = PlayTicks + JudgeCompensate` 与音符 InsertTime 比较得到判定距离 d。SongPlayer 初始化时写死基准 −13 ms（−130000 tick），玩家设置档位（−500~+500）会叠加。自动打歌**动态改写**它以消除帧粒度误差：按键帧设 `JudgeCompensate = InsertTime + 目标判定距离 − PlayTicks`，使 d 精确等于目标值（0=EX 满分，60ms=EXACT 降分）。
- **成绩隔离**：AutoMock 打出的成绩不存档、不上传排行榜。本项目走正规输入通道，不受此限制。
- **排行榜上传开关**：GUI 里的选项，由使用者决定自动打出的成绩是否上传。
- **启动游戏（launch）**：GUI 的单一启动入口。先经 Steam 启动；短时间内游戏进程未出现则自动回退为直接运行游戏程序。使用者不需要选择用哪种方式。
- **配置窗口（Configuration Dialog）**：游戏启动时弹出的 Screen / Graphics quality 设置窗口，需点击 Play! 才进入主界面。启动器可自动跳过它（默认开启，可关闭）。
- **目标得分（Target Score）**：二期功能。使用者输入一个预期的 Sync Rate，自动打歌通过把部分音符打成较低判定（不出 Miss、保持 FC）来精确命中该分数，而不是一味追求满分。控分公式：需降分单点数 `K = num·(1.25 − target/10000)/0.15`，均匀分布到单点上。
- **判定统计（judgement stats）**：一首曲目各判定档位的计数，数据与游戏结算界面同源，但按下列口径呈现：
  - **音符数（note count）**：被判定过的音符总数，每个音符只计一次。游戏内部的 EXACT 计数包含全部 EX，所以音符数 = EXACT 计数 + GREAT + RIGHT + MISS，EX 不再另加。
  - **纯 EXACT**：界面上显示的 EXACT 数 = 游戏的 EXACT 计数 − EX 数，使每个音符只落在 EX / EXACT / GREAT / RIGHT / MISS 五档之一，五档之和等于音符数。
  - **连击总数（total combo）**：游戏结算界面标为“总音符”的那个数，实际是连击总数，长按按持续时间贡献多个。仅作对照显示，不代表音符数。
- **按下次数（presses）**：自动打歌实际发出按键的次数，仅作调试参考；因伴奏音、长按子段、重按等与判定统计不相等。

## 验收

- **FC（Full Combo）**：全连，无断连。
- **AP（All Perfect）**：所有击打均为 Perfect 判定。
