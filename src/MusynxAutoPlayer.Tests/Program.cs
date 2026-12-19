using System;
using System.Collections.Generic;
using MusynxAutoPlayer;

// 调度核心的纯逻辑测试：模拟 60 fps 的 PlayTicks 序列，断言每帧的 Down/Stay 输出。
// Chart.ApplyKnock 模拟游戏 AddButton 的效果：对每个本帧 Down 的轨道，把该轨道第一个未敲音符标记为已敲。
static class Program
{
    const long MS = 10000L;          // 1 ms in ticks
    const long FRAME = 166667L;      // 60 fps 一帧
    static int failed;

    static void Assert(bool cond, string name)
    {
        Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
        if (!cond) failed++;
    }

    sealed class Chart
    {
        public readonly List<NoteView>[] Tracks = new List<NoteView>[SchedulerCore.MaxTracks];
        public Chart() { for (int i = 0; i < Tracks.Length; i++) Tracks[i] = new List<NoteView>(); }
        public void Add(int t, long insert, bool isLong = false, long end = 0, bool beat = false)
        {
            Tracks[t].Add(new NoteView { InsertTime = insert, IsLong = isLong, EndTime = end, IsBeatLine = beat });
        }
        public NoteView At(int t, int i) { return Tracks[t][i]; }
        public int Count(int t) { return Tracks[t].Count; }
        public void MarkKnocked(int t, int i, int grade)
        {
            NoteView n = Tracks[t][i]; n.Knocked = true; n.Grade = grade; Tracks[t][i] = n;
        }
        /// <summary>模拟游戏：本帧 Down 的轨道上第一个未敲音符被敲掉（EX）。</summary>
        public void ApplyKnock(SchedulerCore c)
        {
            for (int t = 0; t < SchedulerCore.MaxTracks; t++)
            {
                if (!c.Down[t]) continue;
                for (int i = 0; i < Tracks[t].Count; i++)
                    if (!Tracks[t][i].Knocked) { MarkKnocked(t, i, 0); break; }
            }
        }
    }

    static int Main()
    {
        Test1_SingleTap();
        Test2_TargetDistance();
        Test3_TargetDistanceLower();
        Test4_LongNote();
        Test5_TwoTracks();
        Test6_ReleaseAndResume();
        Test7_KnockedStats();
        Test8_BeatLine();
        Test9_DenseSameTrack();
        Test10_RetryWhenNotKnocked();
        Test11_StatsComplete();
        Test12_TargetLower();
        Test13_TargetSkipsLong();
        Test14_LowerDistanceSequence();
        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed;
    }

    static void Test1_SingleTap()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(3, 1000 * MS);
        c.Tick(1000 * MS - 1, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(!c.Down[3] && !c.Stay[3], "T1 时刻未到不按");
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[3] && c.Stay[3] && c.Hits == 1, "T1 到点按下"); ch.ApplyKnock(c);
        c.Tick(1000 * MS + FRAME, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(!c.Down[3] && !c.Stay[3], "T1 单点下一帧松开");
        Assert(c.Hits == 1 && c.Ex == 1, "T1 只按一次且统计到 EX");
    }

    static void Test2_TargetDistance()
    {
        // 满分路径：按下时输出目标判定距离 0 与 InsertTime，供动态 JudgeCompensate 精确命中
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(3, 1000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[3], "T2 到点按下");
        Assert(c.TargetInsertTime[3] == 1000 * MS && c.TargetDistance[3] == 0, "T2 目标判定距离=0（满分）");
    }

    static void Test3_TargetDistanceLower()
    {
        // 降分路径：lowerStep=1（所有单点降分），目标判定距离 = 60ms
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(4, 1000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true, 1.0, 600000L);
        Assert(!c.Down[4], "T3 降分音符正常时机不按");
        c.Tick(1000 * MS + 600000L, ch.At, ch.Count, true, 1.0, 600000L);
        Assert(c.Down[4], "T3 降分音符偏晚后按下");
        Assert(c.TargetInsertTime[4] == 1000 * MS && c.TargetDistance[4] == 600000L, "T3 目标判定距离=60ms");
    }

    static void Test4_LongNote()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(1, 1000 * MS, true, 3000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[1] && c.Stay[1], "T4 长按头部按下"); ch.ApplyKnock(c);
        c.Tick(2000 * MS, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(!c.Down[1] && c.Stay[1], "T4 长按中段保持");
        c.Tick(3010 * MS, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(c.Stay[1], "T4 尾部 +20ms 内仍保持（3020ms 才松）");
        c.Tick(3020 * MS, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(!c.Stay[1] && !c.Down[1], "T4 到 EndTime+尾部 松开");
        Assert(c.Hits == 1 && c.Ex == 1, "T4 长按只计一次");
    }

    static void Test5_TwoTracks()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(2, 1000 * MS); ch.Add(5, 1000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[2] && c.Down[5] && c.Hits == 2, "T5 双轨同帧");
    }

    static void Test6_ReleaseAndResume()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(3, 1000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[3], "T6 先按下"); ch.ApplyKnock(c);
        c.Tick(1100 * MS, ch.At, ch.Count, false);
        bool allUp = true;
        for (int t = 0; t < SchedulerCore.MaxTracks; t++) if (c.Down[t] || c.Stay[t]) allUp = false;
        Assert(allUp, "T6 非 active 时全部松开");
        c.Tick(1050 * MS, ch.At, ch.Count, true); ch.ApplyKnock(c);
        Assert(!c.Down[3] && c.Ex == 1, "T6 恢复后跳过已敲音符并统计 EX");
        Assert(c.Hits == 1, "T6 恢复不重复按");
    }

    static void Test7_KnockedStats()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(1, 0); ch.Add(1, 0); ch.Add(1, 0); ch.Add(1, 0); ch.Add(1, 0);
        ch.Add(1, 5000 * MS);
        ch.MarkKnocked(1, 0, 0); ch.MarkKnocked(1, 1, 1); ch.MarkKnocked(1, 2, 2); ch.MarkKnocked(1, 3, 3); ch.MarkKnocked(1, 4, -1);
        c.Tick(0, ch.At, ch.Count, true);
        Assert(c.Ex == 1 && c.Exact == 1 && c.Great == 1 && c.Right == 1 && c.Other == 1, "T7 五档判定统计");
    }

    static void Test8_BeatLine()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(2, 0, beat: true); ch.Add(2, 1000 * MS);
        c.Tick(0, ch.At, ch.Count, true);
        Assert(!c.Down[2] && c.Hits == 0, "T8 跳过 BeatLine");
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[2] && c.Hits == 1, "T8 BeatLine 后的音符正常按");
    }

    static void Test9_DenseSameTrack()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(6, 1000 * MS); ch.Add(6, 1003 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[6] && c.Hits == 1, "T9 同帧只按一个"); ch.ApplyKnock(c);
        c.Tick(1000 * MS + FRAME, ch.At, ch.Count, true);
        Assert(c.Down[6] && c.Hits == 2, "T9 第二个下一帧按");
    }

    static void Test10_RetryWhenNotKnocked()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(4, 1000 * MS);
        c.Tick(1000 * MS, ch.At, ch.Count, true);
        Assert(c.Down[4] && c.Hits == 1, "T10 首次按下");
        // 游戏没敲掉（不调 ApplyKnock）
        c.Tick(1000 * MS + FRAME, ch.At, ch.Count, true);
        Assert(!c.Down[4] && c.Hits == 1, "T10 50ms 内不重复按");
        c.Tick(1000 * MS + FRAME + SchedulerCore.RetryTicks, ch.At, ch.Count, true);
        Assert(c.Down[4] && c.Hits == 2, "T10 超过 50ms 仍未敲掉则重按");
    }

    static void Test11_StatsComplete()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(2, 1000 * MS); ch.Add(2, 2000 * MS); ch.Add(2, 3000 * MS);
        for (int f = 0; f < 130; f++) { long now = 1000 * MS + f * FRAME; c.Tick(now, ch.At, ch.Count, true); ch.ApplyKnock(c); }
        Assert(c.Hits == 3 && c.Ex == 3, "T11 三个单点全部按下并全部统计为 EX");
    }

    static void Test12_TargetLower()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(2, 1000 * MS); ch.Add(2, 2000 * MS); ch.Add(2, 3000 * MS);
        const long lower = 600000L;   // 60ms 偏晚
        // lowerStep=0.5：第 1 个单点累加 0.5（不降）、第 2 个累加 1.0（降）、第 3 个累加 0.5（不降）
        c.Tick(1000 * MS - 1, ch.At, ch.Count, true, 0.5, lower);
        Assert(!c.Down[2], "T12 第1音符（正常）时机前不按");
        c.Tick(1000 * MS, ch.At, ch.Count, true, 0.5, lower);
        Assert(c.Down[2], "T12 第1音符（正常）准时按下"); ch.ApplyKnock(c);

        c.Tick(2000 * MS, ch.At, ch.Count, true, 0.5, lower);
        Assert(!c.Down[2], "T12 第2音符（降分）正常时机不按");
        c.Tick(2000 * MS + lower - 1, ch.At, ch.Count, true, 0.5, lower);
        Assert(!c.Down[2], "T12 第2音符（降分）偏晚量前 1 tick 不按");
        c.Tick(2000 * MS + lower, ch.At, ch.Count, true, 0.5, lower);
        Assert(c.Down[2], "T12 第2音符（降分）偏晚后按下"); ch.ApplyKnock(c);

        c.Tick(3000 * MS, ch.At, ch.Count, true, 0.5, lower);
        Assert(c.Down[2], "T12 第3音符（正常）准时按下");
    }

    static void Test13_TargetSkipsLong()
    {
        var c = new SchedulerCore(); var ch = new Chart();
        // lowerStep=1.0：所有单点都降分，但长按不降分（准时触发）
        ch.Add(1, 1000 * MS, isLong: true, end: 2000 * MS);
        ch.Add(3, 1000 * MS);
        const long lower = 600000L;

        c.Tick(1000 * MS, ch.At, ch.Count, true, 1.0, lower);
        Assert(c.Down[1], "T13 长按不降分、准时按下");
        Assert(!c.Down[3], "T13 单点降分、正常时机不按");
        c.Tick(1000 * MS + lower, ch.At, ch.Count, true, 1.0, lower);
        Assert(c.Down[3], "T13 单点降分、偏晚后按下");
    }

    static void Test14_LowerDistanceSequence()
    {
        // 回归测试：降分距离序列只在「决定降分」时消费一次，等待帧不重复递增 lowerIndex。
        // 否则序列会被等待帧耗尽，后续降分音符全部落到序列末尾的精细距离。
        var c = new SchedulerCore(); var ch = new Chart();
        ch.Add(2, 1000 * MS); ch.Add(2, 2000 * MS); ch.Add(2, 3000 * MS);
        var dists = new long[] { 600000L, 300000L, 100000L };

        // 第1音符：决定降分后多等几帧，距离应保持 60ms
        c.Tick(1000 * MS, ch.At, ch.Count, true, 1.0, 600000L, dists);
        c.Tick(1000 * MS + FRAME, ch.At, ch.Count, true, 1.0, 600000L, dists);
        c.Tick(1000 * MS + 2 * FRAME, ch.At, ch.Count, true, 1.0, 600000L, dists);
        c.Tick(1000 * MS + 600000L, ch.At, ch.Count, true, 1.0, 600000L, dists);
        Assert(c.Down[2] && c.TargetDistance[2] == 600000L, "T14 第1降分音符距离=60ms"); ch.ApplyKnock(c);

        // 第2音符：应取序列第2个 30ms，而非被等待帧耗尽后取末尾 10ms
        c.Tick(2000 * MS, ch.At, ch.Count, true, 1.0, 600000L, dists);
        c.Tick(2000 * MS + 300000L, ch.At, ch.Count, true, 1.0, 600000L, dists);
        Assert(c.Down[2] && c.TargetDistance[2] == 300000L, "T14 第2降分音符距离=30ms"); ch.ApplyKnock(c);

        // 第3音符：取序列第3个 10ms
        c.Tick(3000 * MS, ch.At, ch.Count, true, 1.0, 600000L, dists);
        c.Tick(3000 * MS + 100000L, ch.At, ch.Count, true, 1.0, 600000L, dists);
        Assert(c.Down[2] && c.TargetDistance[2] == 100000L, "T14 第3降分音符距离=10ms");
    }
}
