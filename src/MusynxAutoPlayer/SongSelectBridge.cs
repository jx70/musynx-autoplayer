using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MusynxAutoPlayer
{
    /// <summary>一首曲目的只读视图，用于 GUI 曲目表。</summary>
    public sealed class SongInfo
    {
        public int Index;          // songIndex（选歌场景 package 索引）
        public string RealName;    // 内部名
        public string DisplayName; // 显示名（已清洗颜色标签）
        public int Level;          // 难度等级
        public string HardMode;    // easy / hard / in
    }

    /// <summary>
    /// 选歌桥：枚举选歌场景曲目、按 SongId 跳转进谱，并能在不在选歌场景时自动切换场景。
    /// 所有方法都必须在 Unity 主线程调用（由 Plugin.Update / IPC 主线程队列保证）。
    /// </summary>
    public static class SongSelectBridge
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Regex ColorTag = new Regex("<color=[^>]*>|</color>", RegexOptions.Compiled);

        public static SelectSongController Controller { get; private set; }
        public static string LastError;

        private static FieldInfo packageListField;

        // ---- 一键播放状态机：pendingSongId > 0 表示有待跳转的曲目；TickPlay 每帧推进 ----
        private static int pendingSongId;
        private static bool switchRequested;

        public static bool Refresh()
        {
            Controller = UnityEngine.Object.FindObjectOfType<SelectSongController>();
            LastError = null;
            return Controller != null;
        }

        /// <summary>枚举当前选歌视图的曲目（运行时用）。</summary>
        public static List<SongInfo> ListSongs()
        {
            var result = new List<SongInfo>();
            if (!Refresh())
            {
                LastError = "未找到选歌场景（SelectSongController）";
                return result;
            }
            IList packages = GetPackageList();
            if (packages == null || packages.Count == 0)
            {
                LastError = "选歌场景尚未布局（songInfoPackageList 为空）";
                return result;
            }
            for (int i = 0; i < packages.Count; i++)
            {
                object pkg = packages[i];
                if (pkg == null) continue;
                SongInfo info = FromPackage(pkg);
                if (info != null) result.Add(info);
            }
            return result;
        }

        /// <summary>开始打歌（必须在选中之后约 1.6s 调用，等选中动画完成）。</summary>
        public static bool StartSongNow()
        {
            if (Controller == null && !Refresh()) { LastError = "未找到选歌场景"; return false; }
            Controller.StartSong();
            LastError = null;
            return true;
        }

        /// <summary>请求一键播放某 SongId。主线程调用（IPC 队列）。实际跳转由 TickPlay 每帧推进。</summary>
        public static string RequestPlay(int songId)
        {
            if (pendingSongId == songId)
            {
                Plugin.Log.LogInfo("RequestPlay ignored: already pending songId=" + songId);
                return "OK already queued " + songId;
            }
            pendingSongId = songId;
            switchRequested = false;
            LastError = null;
            Plugin.Log.LogInfo("RequestPlay songId=" + songId);
            return "OK queued play " + songId;
        }

        /// <summary>每帧由 Plugin.Update 调用：推进一键播放（不在选歌场景则自动切场景，等加载完再跳转）。</summary>
        public static void TickPlay()
        {
            if (pendingSongId <= 0) return;

            if (Refresh() && IsSelectReady())
            {
                if (SelectBySongId(pendingSongId))
                {
                    // 等 EnterSpeedUI(0.5s) 完成即可 StartSong，不必等 1.5s 选中动画
                    Plugin.Instance.ScheduleStartSong(0.8f);
                    pendingSongId = 0;
                    switchRequested = false;
                    Plugin.Log.LogInfo("TickPlay: selected, starting song");
                }
                return;
            }

            // 不在选歌场景或尚未布局：切一次场景（LoadScene 是异步的，下一帧再检测）
            if (!switchRequested)
            {
                switchRequested = true;
                SwitchToSelectScene();
            }
        }

        // ---------- 内部 ----------

        /// <summary>记录上一次定位失败的标识，避免每帧刷屏。</summary>
        private static string lastFailKey;

        private static bool SelectBySongId(int songId)
        {
            // songId 末尾两位编码难度/键数：01/02/03=4T easy/hard/in，11/12/13=6T easy/hard/in
            int tail = songId % 100;
            int hard = tail % 10 - 1;
            int button = (tail >= 10) ? 6 : 4;
            if (hard < 0 || hard > 2 || (button != 4 && button != 6))
            {
                FailLog(songId, "bad tail " + tail);
                return false;
            }

            // 1. 同步 UserMemory 键数/难度
            SetStaticProperty(typeof(UserMemory), "ButtonNumber", button);
            SetStaticProperty(typeof(UserMemory), "IsHard", hard);

            // 2. 定位对应键数+难度的完整曲目列表
            string sfx = (button == 4) ? "4T" : "6T";
            string dif = (hard == 0) ? "Easy" : (hard == 1) ? "Hard" : "In";
            IList coreList = GetField(Controller, "songInfoCore" + dif + "List" + sfx) as IList;
            if (coreList == null || coreList.Count == 0)
            {
                FailLog(songId, "core list empty " + dif + sfx);
                return false;
            }

            // 3. 在完整列表里找目标 index
            int target = -1;
            for (int i = 0; i < coreList.Count; i++)
            {
                object sid = GetMember(coreList[i], "SongId");
                if (sid is int && (int)sid == songId) { target = i; break; }
            }
            if (target < 0)
            {
                FailLog(songId, "not found in " + dif + sfx + " (count=" + coreList.Count + ")");
                return false;
            }

            // 4. 更新 Controller 内部状态到目标键数/难度
            Controller.songIndex = target;
            SetField(Controller, "difficuylty", (Difficuylty)hard);
            SetField(Controller, "songInfoCoreList", coreList);
            SetField(Controller, "songInfoCoreEasyList", GetField(Controller, "songInfoCoreEasyList" + sfx));
            SetField(Controller, "songInfoCoreHardList", GetField(Controller, "songInfoCoreHardList" + sfx));
            SetField(Controller, "songInfoCoreInList", GetField(Controller, "songInfoCoreInList" + sfx));

            // 5. list mode：更新列表显示并选中（ChangeShowSmall 按 songIndex 刷新列表，[9] 即当前选中项）
            Controller.ChangeShowSmall();
            Controller.SmallSelectCurrentSong();
            lastFailKey = null;
            Plugin.Log.LogInfo("SelectBySongId: selected songId=" + songId + " at " + dif + sfx + " index=" + target);
            return true;
        }

        private static void FailLog(int songId, string reason)
        {
            string key = songId + "/" + reason;
            if (key != lastFailKey)
            {
                lastFailKey = key;
                Plugin.Log.LogWarning("SelectBySongId failed: songId=" + songId + " (" + reason + ")");
            }
        }

        private static object GetField(object target, string name)
        {
            FieldInfo f = target.GetType().GetField(name, All);
            return f == null ? null : f.GetValue(target);
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, All);
            if (f != null) f.SetValue(target, value);
        }

        private static void SetStaticProperty(Type t, string name, object value)
        {
            PropertyInfo p = t.GetProperty(name, StaticAll);
            if (p != null) p.SetValue(null, value, null);
        }

        /// <summary>选歌场景是否已初始化：Awake 完成后 songInfoCoreList 非空。</summary>
        private static bool IsSelectReady()
        {
            IList coreList = GetField(Controller, "songInfoCoreList") as IList;
            return coreList != null && coreList.Count > 0;
        }

        /// <summary>切到选歌场景（list mode / SmallSelectSongScene）。直接加载，跳过 WaitingLoadScene 的全量背景图预加载。</summary>
        private static void SwitchToSelectScene()
        {
            try
            {
                PropertyInfo sceneProp = typeof(UserMemory)
                    .GetProperty("SceneName", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (sceneProp != null) sceneProp.SetValue(null, "SmallSelectSongScene", null);

                SceneManager.LoadSceneAsync("SmallSelectSongScene");
                Plugin.Log.LogInfo("SwitchToSelectScene: loading SmallSelectSongScene directly");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("SwitchToSelectScene failed: " + e.Message);
            }
        }

        // ---------- 反射 ----------

        private static IList GetPackageList()
        {
            if (Controller == null) return null;
            if (packageListField == null)
                packageListField = Controller.GetType().GetField("songInfoPackageList", All);
            return packageListField == null ? null : packageListField.GetValue(Controller) as IList;
        }

        private static SongInfo FromPackage(object pkg)
        {
            object core = GetMember(pkg, "songInfoCore");
            if (core == null) return null;

            var info = new SongInfo();
            object idx = GetMember(pkg, "Index");
            info.Index = idx == null ? -1 : (int)idx;
            info.RealName = GetMember(core, "RealName") as string ?? "?";
            info.HardMode = GetMember(core, "hardMode") as string ?? "?";
            object lv = GetMember(core, "level");
            info.Level = lv == null ? 0 : (int)lv;

            object composers = GetMember(core, "songComposersInfo");
            string raw = GetMember(composers, "songNameInfo") as string;
            info.DisplayName = string.IsNullOrEmpty(raw) ? info.RealName : ColorTag.Replace(raw, string.Empty);
            return info;
        }

        private static object GetMember(object obj, string name)
        {
            if (obj == null) return null;
            Type t = obj.GetType();
            FieldInfo f = t.GetField(name, All);
            if (f != null) return f.GetValue(obj);
            PropertyInfo p = t.GetProperty(name, All);
            return p != null ? p.GetValue(obj, null) : null;
        }

        /// <summary>主线程执行 IPC 的 LIST / PLAY 命令。</summary>
        public static string HandleMainThread(string op, string arg)
        {
            if (op == "LIST")
            {
                List<SongInfo> songs = ListSongs();
                if (songs.Count == 0) return "ERR " + (LastError ?? "empty");
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("OK list=").Append(songs.Count);
                foreach (SongInfo s in songs)
                {
                    sb.Append(';').Append(s.Index).Append('|').Append(s.RealName)
                      .Append('|').Append(s.DisplayName).Append('|').Append(s.Level).Append('|').Append(s.HardMode);
                }
                return sb.ToString();
            }
            if (op == "PLAY")
            {
                int songId;
                if (!int.TryParse(arg, out songId)) return "ERR songId must be integer";
                return RequestPlay(songId);
            }
            return "ERR unknown op " + op;
        }
    }
}
