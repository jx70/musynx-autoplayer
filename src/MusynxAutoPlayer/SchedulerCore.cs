using System;

namespace MusynxAutoPlayer
{
    /// <summary>单个音符的只读视图（ticks，1 tick = 100 ns，与游戏 PlayTicks 同单位）。</summary>
    public struct NoteView
    {
        public long InsertTime;
        public long EndTime;      // 仅长按有效
        public bool IsLong;
        public bool Knocked;
        public bool IsBeatLine;
        public int Grade;         // 游戏的 KnockGrade：0=EX 1=EXACT 2=GREAT 3=RIGHT -1=MISS
    }

    /// <summary>
    /// 纯逻辑调度核心：不依赖任何游戏类型，可独立测试。
    /// 每帧 Tick 一次；输出 Down[track]（本帧按下边沿）与 Stay[track]（本帧保持按住）。
    /// 判定时刻的精确对齐不在这里做：这里只决定「哪一帧按」，实际 knockDistance 由
    /// InputPatches 在 AddButton 前动态改写 JudgeCompensate 来精确控制（见 TargetInsertTime/TargetDistance）。
    /// </summary>
    public sealed class SchedulerCore
    {
        public const int MaxTracks = 9;
        /// <summary>长按尾部多按 20 ms，保证游戏的 EndKnock 在松手前被触发。</summary>
        public const long HoldTailTicks = 200000L;

        private readonly int[] nextIdx = new int[MaxTracks];
        private readonly long[] heldUntil = new long[MaxTracks];
        private readonly long[] pressedAt = new long[MaxTracks];   // >0 表示已对该音符发出按下，等待游戏 Knocked
        /// <summary>按下后超过这个时间仍未被敲掉则重按（游戏音符对象未生成时 Knock 会失败）。</summary>
        public const long RetryTicks = 500000L;

        private double lowerAccum;   // 目标得分降分的浮点累加器（保证均匀且总数精确）
        private readonly int[] lowerState = new int[MaxTracks];   // 当前音符的降分决策：0=未决 1=不降 2=降
        private readonly long[] lowerDistance = new long[MaxTracks];   // 当前降分音符已确定的判定距离（决定时缓存，避免每帧取序列）
        private int lowerIndex;      // 已消费的降分音符序号（用于按序列取精细距离）

        public readonly bool[] Down = new bool[MaxTracks];
        public readonly bool[] Stay = new bool[MaxTracks];

        /// <summary>本帧按下音符的目标判定距离（knockDistance，ticks）：0=EX 满分，lowerDelayTicks=EXACT 降分。</summary>
        public readonly long[] TargetDistance = new long[MaxTracks];
        /// <summary>本帧按下音符的 InsertTime。InputPatches 用 JC = InsertTime + TargetDistance - PlayTicks 精确判定。</summary>
        public readonly long[] TargetInsertTime = new long[MaxTracks];

        // 统计（自上次 ResetStats 起）
        public int Hits;
        public int Ex;
        public int Exact;
        public int Great;
        public int Right;
        public int Other;

        /// <param name="active">false 时不输出任何按键并复位进度（暂停/未在游玩/开关关闭）。</param>
        /// <param name="lowerStep">目标得分模式：每个单点音符被降分的概率（= 需降分单点数 / 单点总数）；0 表示全 EX（不降分）。</param>
        /// <param name="lowerDelayTicks">降分音符的默认目标判定距离（tick）。600000=60ms 落在 EXACT 档，只损失 exAccuracy、不损失 baseAccuracy。</param>
        /// <param name="lowerDistances">降分音符按降分顺序使用的目标判定距离序列；null 表示全部用 lowerDelayTicks。用于在末尾放 1~2 个「精细音符」精确补掉小数余量。</param>
        public void Tick(long now,
                         Func<int, int, NoteView> noteAt, Func<int, int> countOf, bool active,
                         double lowerStep = 0, long lowerDelayTicks = 600000L, long[] lowerDistances = null)
        {
            Array.Clear(Down, 0, MaxTracks);
            Array.Clear(TargetDistance, 0, MaxTracks);
            Array.Clear(TargetInsertTime, 0, MaxTracks);
            if (!active)
            {
                Release();
                return;
            }

            for (int t = 0; t < MaxTracks; t++)
            {
                // 长按：保持到 EndTime(+尾部) 后松开
                if (heldUntil[t] != 0)
                {
                    if (now >= heldUntil[t])
                    {
                        heldUntil[t] = 0;
                        Stay[t] = false;
                    }
                    else
                    {
                        Stay[t] = true;
                    }
                }
                else
                {
                    Stay[t] = false;
                }

                int count = countOf(t);
                while (nextIdx[t] < count)
                {
                    NoteView n = noteAt(t, nextIdx[t]);
                    if (!n.Knocked) break;
                    Count(n.Grade);
                    nextIdx[t]++;
                    pressedAt[t] = 0;
                    lowerState[t] = 0;
                    lowerDistance[t] = 0;
                }
                if (nextIdx[t] >= count) continue;

                NoteView cur = noteAt(t, nextIdx[t]);
                if (cur.IsBeatLine)
                {
                    nextIdx[t]++;
                    continue;
                }

                // 目标得分：仅单点音符参与降分；长按保持 EX（长按与子段的判定/连击复杂，不打偏）。
                // 降分决策在音符首次到达 InsertTime 时做出并固定（否则等待期间每帧累加会重复降分）。
                bool isLong = cur.IsLong;
                if (!isLong && lowerState[t] == 0 && now >= cur.InsertTime)
                {
                    lowerState[t] = TakeLower(lowerStep) ? 2 : 1;
                    if (lowerState[t] == 2)
                        lowerDistance[t] = NextLowerDistance(lowerDelayTicks, lowerDistances);
                }
                bool isLower = lowerState[t] == 2;
                long distance = isLower ? lowerDistance[t] : 0L;
                long fireAt = cur.InsertTime + distance;

                bool awaiting = pressedAt[t] != 0 && now - pressedAt[t] <= RetryTicks;
                if (!awaiting && now >= fireAt)
                {
                    Down[t] = true;
                    Stay[t] = true;
                    Hits++;
                    heldUntil[t] = isLong ? cur.EndTime + HoldTailTicks : 0L;
                    pressedAt[t] = now;
                    TargetDistance[t] = distance;
                    TargetInsertTime[t] = cur.InsertTime;
                }
            }
        }

        private bool TakeLower(double lowerStep)
        {
            if (lowerStep <= 0) return false;
            lowerAccum += lowerStep;
            if (lowerAccum >= 1.0)
            {
                lowerAccum -= 1.0;
                return true;
            }
            return false;
        }

        private long NextLowerDistance(long fallback, long[] lowerDistances)
        {
            if (lowerDistances != null && lowerDistances.Length > 0)
            {
                int i = lowerIndex < lowerDistances.Length ? lowerIndex : lowerDistances.Length - 1;
                lowerIndex++;
                return lowerDistances[i];
            }
            return fallback;
        }

        /// <summary>复位进度与按键状态。统计不清零。</summary>
        public void Release()
        {
            Array.Clear(Down, 0, MaxTracks);
            Array.Clear(Stay, 0, MaxTracks);
            Array.Clear(heldUntil, 0, MaxTracks);
            Array.Clear(pressedAt, 0, MaxTracks);
            Array.Clear(nextIdx, 0, MaxTracks);
            Array.Clear(TargetDistance, 0, MaxTracks);
            Array.Clear(TargetInsertTime, 0, MaxTracks);
            Array.Clear(lowerState, 0, MaxTracks);
            lowerAccum = 0;
            lowerIndex = 0;
        }

        public void ResetStats()
        {
            Hits = Ex = Exact = Great = Right = Other = 0;
        }

        public string Stats()
        {
            return "hits=" + Hits + " ex=" + Ex + " exact=" + Exact
                 + " great=" + Great + " right=" + Right + " other=" + Other;
        }

        private void Count(int grade)
        {
            switch (grade)
            {
                case 0: Ex++; break;
                case 1: Exact++; break;
                case 2: Great++; break;
                case 3: Right++; break;
                default: Other++; break;
            }
        }
    }
}
