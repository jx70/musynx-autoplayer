using System;
using System.Collections;
using System.Collections.Generic;
using BMSLib;

namespace MusynxAutoPlayer
{
    /// <summary>
    /// 把 GameBridge 的快照喂给 SchedulerCore，并维护对外状态（供 IPC 上报）。
    /// Tick() 由 InputPatches 在 TouchButtonClass.UpdateButtons 的 Prefix 里就地调用——
    /// 那时 SongPlayer 已经把本帧的 PlayTicks 累加完，是判定误差最小的时机。
    /// </summary>
    public static class AutoplayScheduler
    {
        public static readonly GameBridge Bridge = new GameBridge();
        public static readonly SchedulerCore Core = new SchedulerCore();

        public static long LastPlayTicks;
        public static string Status = "idle";
        private static bool wasPlaying;

        private static double lowerStep;
        private static long[] lowerDistances;
        /// <summary>目标得分降分偏晚量：60ms 落在 EXACT 档（45~90ms），只损失 exAccuracy 项、不损失 baseAccuracy 项。</summary>
        private const long LowerDelayTicks = 600000L;
        /// <summary>满分（每个 EX 的 |d|=0）时 exAccuracy 项的贡献率 = 0.05 + 0.1 = 0.15，对应 Sync 上限 125.00%。</summary>
        private const double ExMaxAccuracy = 0.15;

        /// <summary>
        /// 游戏自己的计数器（与结算界面同源），按本项目口径呈现：
        /// notes = 音符数（每个音符一次）= TotalExact(含EX) + Great + Right + Miss；
        /// exact = 纯 EXACT = TotalExact − TotalEx；combo = 结算界面标为“总音符”的连击总数（仅对照）。
        /// </summary>
        public static string GameStats()
        {
            int ex = JudgeGrade.TotalEx, exactRaw = JudgeGrade.TotalExact, great = JudgeGrade.TotalGreat,
                right = JudgeGrade.TotalRight, miss = JudgeGrade.TotalMiss, combo = JudgeGrade.TotalCombo;
            int exact = exactRaw - ex;
            return "notes=" + (exactRaw + great + right + miss)
                 + " combo=" + combo
                 + " ex=" + ex + " exact=" + exact + " great=" + great + " right=" + right + " miss=" + miss
                 + " presses=" + Core.Hits;
        }

        public static void LogGameStats(string when)
        {
            Plugin.Log.LogInfo("JudgeGrade " + when + ": " + GameStats());
        }

        /// <summary>
        /// 每帧由 Plugin.Update 调用（UpdateButtons 只在 Playing 时被游戏调用，不能在那里检测歌曲结束）。
        /// 只负责状态文字与开始/结束沿的日志；不参与 Tick 的决策。
        /// </summary>
        public static void Observe()
        {
            bool active = ComputeActive();
            if (active && !wasPlaying)
            {
                Core.Release();
                Core.ResetStats();
                PlanTarget();
                Plugin.Log.LogInfo("Autoplay started. player=" + Bridge.PlayerTypeName
                                   + " judgeCompensate=" + Bridge.JudgeCompensate
                                   + " tracks=" + DescribeTracks());
            }
            if (!active && wasPlaying)
            {
                Core.Release();
                LogGameStats("at end of song");
            }
            wasPlaying = active;
        }

        /// <summary>
        /// 目标得分规划：读取本谱判定音符数 num（单点+长按头）与单点数 taps，按目标 Sync Rate 反推
        /// 需要降分的单点音符数 K，换算成每个单点的降分概率 lowerStep（浮点，均匀且总数精确）。
        /// </summary>
        private static void PlanTarget()
        {
            lowerStep = 0;
            lowerDistances = null;
            int target = Plugin.TargetScore.Value;
            if (target <= 0) return;    // 0 = 不限，全 EX

            int num = 0, taps = 0;
            for (int t = 0; t < SchedulerCore.MaxTracks; t++)
            {
                IList list = Bridge.GetTrack(t);
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    NoteEntity ne = Bridge.GetNoteEntity(list[i]);
                    if (ne == null) continue;
                    NoteEntity.NoteType ty = ne.Type;
                    if (ty == NoteEntity.NoteType.Note) { num++; taps++; }
                    else if (ty == NoteEntity.NoteType.LongNote) { num++; }
                }
            }
            if (num <= 0 || taps <= 0)
            {
                Plugin.Log.LogWarning("TargetScore: no lowerable notes (num=" + num + " taps=" + taps + ")");
                return;
            }

            // 满分 syncNumber/10000 = 1 + 0.15 + 0.1 = 1.25；每个单点降分只损失 exAccuracy 项。
            // target/10000 = 1.25 − 0.15·K/num  =>  K = num·(1.25 − target/10000)/0.15
            double need = (1.25 - target / 10000.0) * num / ExMaxAccuracy;
            if (need <= 0)
            {
                Plugin.Log.LogWarning("TargetScore " + target + " 高于本谱可达上限，按全 EX 打。");
                return;
            }

            // 构造降分距离序列：K 个 EXACT(60ms) 全额降分 + 1~2 个「精细音符」精确补小数余量。
            // 精细音符打 EX 内的精确距离 δ，其 exAccuracy = 0.15 − 0.1·δ/450000，可连续减少 0~0.1。
            int k = (int)Math.Floor(need);
            double rem = need - k;                 // ∈ [0,1)
            var distances = new List<long>();
            for (int i = 0; i < k; i++) distances.Add(LowerDelayTicks);

            double remEx = ExMaxAccuracy * rem;    // 需精细减少的 exAccuracy ∈ [0, 0.15)
            if (remEx > 1e-9)
            {
                if (remEx <= 0.1)
                {
                    // 1 个精细音符：δ = 450000·(remEx/0.1) = 675000·rem
                    distances.Add(ClampExDistance((long)(675000.0 * rem)));
                }
                else
                {
                    // 2 个：一个 45ms 边界 EX（减 ≈0.1）+ 一个余量
                    distances.Add(449999L);
                    double rem2 = rem - 2.0 / 3.0;
                    if (rem2 > 1e-9) distances.Add(ClampExDistance((long)(675000.0 * rem2)));
                }
            }

            int lowerCount = distances.Count;
            if (lowerCount <= 0) return;
            if (lowerCount > taps) lowerCount = taps;
            lowerStep = (double)lowerCount / taps;
            lowerDistances = distances.ToArray();

            Plugin.Log.LogInfo("TargetScore=" + target + " num=" + num + " taps=" + taps
                               + " lowerK=" + k + " rem=" + rem.ToString("F4")
                               + " lowerCount=" + lowerCount + " lowerStep=" + lowerStep.ToString("F4"));
        }

        /// <summary>把精细距离钳到 EX 窗口内（严格 &lt; 450000）。</summary>
        private static long ClampExDistance(long d)
        {
            if (d < 0) return 0;
            if (d > 449999) return 449999;
            return d;
        }

        /// <summary>自行判断本帧是否应自动打，不依赖 Observe 是否运行过。</summary>
        private static bool ComputeActive()
        {
            bool enabled = Plugin.Enabled.Value;
            bool hasPlayer = Bridge.Refresh();
            bool active = enabled && hasPlayer && Bridge.IsPlaying;

            string s = !enabled ? "disabled" : !hasPlayer ? "no-player" : active ? "playing" : "not-playing";
            if (s != Status)
            {
                Plugin.Log.LogInfo("Autoplay status: " + Status + " -> " + s
                                   + (hasPlayer ? " (player=" + Bridge.PlayerTypeName + ")" : ""));
                Status = s;
            }
            return active;
        }

        public static bool IsVirtualDown(int track) { return Core.Down[track]; }
        public static bool IsVirtualStay(int track) { return Core.Stay[track]; }

        public static void Tick()
        {
            if (!ComputeActive())      // 自行判断：开关 / 当前 SongPlayer / 是否 Playing
            {
                Core.Release();
                return;
            }
            LastPlayTicks = Bridge.PlayTicks;
            Core.Tick(Bridge.PlayTicks, NoteAt, CountOf, true, lowerStep, LowerDelayTicks, lowerDistances);
        }

        private static NoteView NoteAt(int track, int index)
        {
            IList list = Bridge.GetTrack(track);
            if (list == null || index >= list.Count) return new NoteView();
            NoteEntity ne = Bridge.GetNoteEntity(list[index]);
            if (ne == null) return new NoteView { IsBeatLine = true };

            NoteView v = new NoteView();
            v.InsertTime = ne.InsertTime;
            v.Knocked = ne.Knocked;
            v.Grade = ne.KnockGrade;
            v.IsBeatLine = ne.Type == NoteEntity.NoteType.BeatLine;
            LongNote ln = ne as LongNote;
            LongNoteSub ls = ne as LongNoteSub;
            if (ln != null) { v.IsLong = true; v.EndTime = ln.EndTime; }
            else if (ls != null) { v.IsLong = true; v.EndTime = ls.EndTime; }
            return v;
        }

        private static int CountOf(int track)
        {
            IList list = Bridge.GetTrack(track);
            return list == null ? 0 : list.Count;
        }

        /// <summary>启动时打印各轨道音符数，用于确认 4K/6K 实际使用哪些轨道。</summary>
        private static string DescribeTracks()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append('[');
            for (int t = 0; t < SchedulerCore.MaxTracks; t++)
            {
                if (t > 0) sb.Append(' ');
                sb.Append(t).Append(':').Append(CountOf(t));
            }
            sb.Append(']');
            return sb.ToString();
        }

        public static void ResetStats() { Core.ResetStats(); }
        public static string Stats() { return GameStats(); }
    }
}
