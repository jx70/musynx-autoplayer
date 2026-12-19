using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BMSLib;

namespace MusynxAutoPlayer
{
    /// <summary>
    /// 访问当前 SongPlayer。游戏有 20 个皮肤、各有一个 SongPlayer 子类（UI0_SongPlayer…UIJ_SongPlayer），
    /// 它们的嵌套 NoteEntitySheath 类型也各不相同，所以按运行时类型缓存反射信息，不硬编码类名。
    /// 当前 SongPlayer 从 TouchButtonClass.touchResponse（static）取得。
    /// </summary>
    public sealed class GameBridge
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo TouchResponseField =
            typeof(TouchButtonClass).GetField("touchResponse", StaticAll);

        private static readonly Dictionary<Type, Access> AccessCache = new Dictionary<Type, Access>();
        private static readonly Dictionary<Type, FieldInfo> SheathFieldCache = new Dictionary<Type, FieldInfo>();

        private sealed class Access
        {
            public PropertyInfo PlayTicks;
            public PropertyInfo JudgeCompensate;
            public MethodInfo JudgeCompensateSetter;
            public PropertyInfo PlayStatus;
            public FieldInfo NoteByTrack;
        }

        /// <summary>当前 SongPlayer 实例（反射访问）；null 表示当前没有。</summary>
        public object Player { get; private set; }
        public long PlayTicks { get; private set; }
        public long JudgeCompensate { get; private set; }
        public bool IsPlaying { get; private set; }
        public int TrackCount { get { return tracks == null ? 0 : tracks.Length; } }
        public string PlayerTypeName { get { return Player != null ? Player.GetType().Name : "<none>"; } }

        private IList[] tracks;

        /// <summary>每帧刷新快照。返回 false 表示当前没有可用的 SongPlayer。</summary>
        public bool Refresh()
        {
            Player = null;
            tracks = null;
            IsPlaying = false;

            if (TouchResponseField == null) return false;
            object p = TouchResponseField.GetValue(null);
            if (p == null) return false;

            Access a = GetAccess(p.GetType());
            if (a.PlayStatus == null || a.PlayTicks == null || a.NoteByTrack == null) return false;

            object ps = a.PlayStatus.GetValue(p, null);
            IsPlaying = ps != null && (PlayStatus)ps == PlayStatus.Playing;
            PlayTicks = (long)a.PlayTicks.GetValue(p, null);
            JudgeCompensate = a.JudgeCompensate != null ? (long)a.JudgeCompensate.GetValue(p, null) : 0L;
            tracks = a.NoteByTrack.GetValue(p) as IList[];
            Player = p;
            return true;
        }

        public IList GetTrack(int track)
        {
            return tracks != null && track >= 0 && track < tracks.Length ? tracks[track] : null;
        }

        /// <summary>
        /// 动态改写当前 SongPlayer 的 JudgeCompensate（private setter，反射调用）。
        /// 判定式 knockDistance = PlayTicks + JudgeCompensate - InsertTime，因此设为
        /// InsertTime + targetDistance - PlayTicks 即可让本帧按下的音符精确命中目标判定距离（0=EX 满分 / 60ms=EXACT 降分）。
        /// </summary>
        public void SetJudgeCompensate(long value)
        {
            if (Player == null) return;
            Access a = GetAccess(Player.GetType());
            if (a.JudgeCompensateSetter != null)
                a.JudgeCompensateSetter.Invoke(Player, new object[] { value });
        }

        /// <summary>从 NoteEntitySheath 取出强类型的 BMSLib.NoteEntity。</summary>
        public NoteEntity GetNoteEntity(object sheath)
        {
            if (sheath == null) return null;
            Type st = sheath.GetType();
            FieldInfo f;
            if (!SheathFieldCache.TryGetValue(st, out f))
            {
                f = st.GetField("noteEntity", All);
                SheathFieldCache[st] = f;
            }
            return f != null ? f.GetValue(sheath) as NoteEntity : null;
        }

        private static Access GetAccess(Type t)
        {
            Access a;
            if (!AccessCache.TryGetValue(t, out a))
            {
                a = new Access();
                a.PlayTicks = t.GetProperty("PlayTicks", All);
                a.JudgeCompensate = t.GetProperty("JudgeCompensate", All);
                a.JudgeCompensateSetter = a.JudgeCompensate != null ? a.JudgeCompensate.GetSetMethod(true) : null;
                a.PlayStatus = t.GetProperty("playStatus", All);
                a.NoteByTrack = t.GetField("noteByTrack", All);
                AccessCache[t] = a;
            }
            return a;
        }
    }
}
