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
    /// 判定条件：now >= InsertTime - judgeCompensate - earlyTicks（游戏在 AddButton 里用 PlayTicks + JudgeCompensate 判定）。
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

        public readonly bool[] Down = new bool[MaxTracks];
        public readonly bool[] Stay = new bool[MaxTracks];

        // 统计（自上次 ResetStats 起）
        public int Hits;
        public int Ex;
        public int Exact;
        public int Great;
        public int Right;
        public int Other;

        /// <param name="active">false 时不输出任何按键并复位进度（暂停/未在游玩/开关关闭）。</param>
        public void Tick(long now, long judgeCompensate, long earlyTicks,
                         Func<int, int, NoteView> noteAt, Func<int, int> countOf, bool active)
        {
            Array.Clear(Down, 0, MaxTracks);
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
                }
                if (nextIdx[t] >= count) continue;

                NoteView cur = noteAt(t, nextIdx[t]);
                if (cur.IsBeatLine)
                {
                    nextIdx[t]++;
                    continue;
                }

                bool awaiting = pressedAt[t] != 0 && now - pressedAt[t] <= RetryTicks;
                if (!awaiting && now >= cur.InsertTime - judgeCompensate - earlyTicks)
                {
                    Down[t] = true;
                    Stay[t] = true;
                    Hits++;
                    heldUntil[t] = cur.IsLong ? cur.EndTime + HoldTailTicks : 0L;
                    pressedAt[t] = now;
                }
            }
        }

        /// <summary>复位进度与按键状态。统计不清零。</summary>
        public void Release()
        {
            Array.Clear(Down, 0, MaxTracks);
            Array.Clear(Stay, 0, MaxTracks);
            Array.Clear(heldUntil, 0, MaxTracks);
            Array.Clear(pressedAt, 0, MaxTracks);
            Array.Clear(nextIdx, 0, MaxTracks);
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
