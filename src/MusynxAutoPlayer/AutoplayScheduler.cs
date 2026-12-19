using System;
using System.Collections;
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
        public const long TicksPerMs = 10000L;

        public static readonly GameBridge Bridge = new GameBridge();
        public static readonly SchedulerCore Core = new SchedulerCore();

        public static long LastPlayTicks;
        public static string Status = "idle";
        private static bool wasPlaying;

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
            Core.Tick(Bridge.PlayTicks, Bridge.JudgeCompensate,
                      (long)Plugin.EarlyMs.Value * TicksPerMs,
                      NoteAt, CountOf, true);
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
