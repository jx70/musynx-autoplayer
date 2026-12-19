# ADR 0002: 打歌引擎自建调度，不复用游戏自带 AutoMock

## 状态

已采纳（2026-12-19）。替代最初的「先试 AutoMock」方案。

## 背景

自动打歌需要按谱面时间触发按键。原本有两条路：

1. **复用 `TouchButtonClass.SetMockAuto()`**：游戏自带的自动打谱开关。
2. **自建调度**：插件读 `noteByTrack[track]` 中每个音符的 `InsertTime`，在谱面时钟到达时调用 `SongPlayer.AddButton(track)`。

## 决定

**直接采用自建调度**，不复用 `SetMockAuto`。但调度结构参照 AutoMock 的官方循环写法。

## 理由

反编译确认 `SetMockAuto()` 的本体是：

```csharp
public static void SetMockAuto()
{
    if (Debug.isDebugBuild)
    {
        autoFingerTouch.onScreen = true;
    }
}
```

`Debug.isDebugBuild` 在 Steam 正式版中恒为 false（Unity 非开发构建的固有行为），因此该函数在正式版中**是空操作**。AutoMock 这条路在发布版游戏里根本无法启用，不存在「先试」的余地。

此外 AutoMock 即使可用也不理想：

- 它直接调 `NoteEntity.Knock(PlayTicks)`，**绕开 `AddButton` 正规输入通道**，不触发键音，不加 `JudgeCompensate` 判定补偿。
- 它的成绩被三处守卫隔离（`UserMemory.SaveSyncNumber`、`UserMemory.SaveUploadScore`、`SongInfoCore.UploadScore` 都检查 `TouchButtonClass.AutoMock`），不存档、不上传。

而 `SongPlayer.AddButton(int track)` 是玩家正常按键走的通道：`Knock(PlayTicks + JudgeCompensate)` + `PlayWAVById` 键音。走这条通道，行为与真人一致，成绩正常结算，GUI 可以正常决定是否上传排行榜。

## 参考实现

AutoMock 的 `SongPlayer.Update()` 打谱循环是官方写好的调度骨架，自建调度照抄其结构：

```csharp
// 播放阶段：按轨道遍历，到达时间的音符调 AddButton
int num = 1;
while (enabled && num < 9)
{
    while (knockIndex[num] < noteByTrack[num].Count && noteByTrack[num][knockIndex[num]].Knocked)
        knockIndex[num]++;
    if (knockIndex[num] < noteByTrack[num].Count
        && noteByTrack[num][knockIndex[num]].InsertTime <= PlayTicks + JudgeGrade.AutoDelay)
    {
        AddButton(num);                       // 改走正规输入通道
        knockIndex[num]++;
    }
    num++;
}
```

与 AutoMock 的差异：`AddButton` 而非 `Knock`；`JudgeCompensate` 由 `AddButton` 内部处理；长按需在 `EndTime` 时松开（`LiftUp`），AutoMock 用伪造手指 `autoFingerTouch` 处理，自建调度需自行管理按住状态。

## 后果

- 需要运行时验证：判定窗口单位（`450000/900000/1500000/2500000` 是微秒还是其它刻度）、`PlayTicks` 与真实时间的换算、`AutoDelay=75000` 的含义。
- 插件每帧需在 `SongPlayer.Update()` 之后运行（BepInEx 的 LateUpdate 或手动 Harmony Postfix），避免与游戏自身的 `knockIndex` 推进冲突。
- 24 个皮肤各有一份 `SongPlayer` 子类，注入点按字段签名（`noteByTrack`、`knockIndex`、`PlayTicks`）动态定位。
