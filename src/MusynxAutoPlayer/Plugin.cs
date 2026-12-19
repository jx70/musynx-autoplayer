using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MusynxAutoPlayer
{
    [BepInPlugin(Plugin.Guid, Plugin.Name, Plugin.Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "musynx.autoplayer";
        public const string Name = "MUSYNX AutoPlayer";
        public const string Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> UploadLeaderboard;
        internal static ConfigEntry<int> TargetScore;
        internal static ConfigEntry<int> IpcPort;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Enabled = Config.Bind("Autoplay", "Enabled", true,
                "自动打歌总开关。开启后进入任何谱面（手动进游戏进谱面，或由启动器跳转）都会自动开始打。");
            UploadLeaderboard = Config.Bind("Autoplay", "UploadLeaderboard", true,
                "自动打出的成绩是否允许上传 Steam 排行榜。");
            TargetScore = Config.Bind("Autoplay", "TargetScore", 0,
                "目标 Sync Rate（×100，如 12000=120.00%）。0=不限（全 EX）。插件会把部分单点打成 EXACT 来精确控分、保持 FC。");
            ToggleKey = Config.Bind("Autoplay", "ToggleKey", new KeyboardShortcut(KeyCode.F9),
                "游戏内切换自动打歌的热键。");
            IpcPort = Config.Bind("Launcher", "IpcPort", 47991,
                "与 GUI 启动器通信的本机 TCP 端口（仅 127.0.0.1）。");

            new Harmony(Guid).PatchAll(typeof(InputPatches));
            IpcServer.Start(IpcPort.Value);

            Log.LogInfo(Name + " " + Version + " loaded. Autoplay=" + Enabled.Value
                        + " UploadLeaderboard=" + UploadLeaderboard.Value
                        + " IpcPort=" + IpcPort.Value);
        }

        private void Update()
        {
            IpcServer.DrainQueue();
            SongSelectBridge.TickPlay();
            AutoplayScheduler.Observe();
            if (ToggleKey.Value.IsDown())
            {
                Enabled.Value = !Enabled.Value;
                Log.LogInfo("Autoplay toggled " + (Enabled.Value ? "ON" : "OFF") + " (hotkey)");
            }
        }

        /// <summary>选中歌曲后延迟调用 StartSong（等游戏 1.5s 选中动画完成）。</summary>
        public void ScheduleStartSong(float delay) => StartCoroutine(CoStartSong(delay));

        private System.Collections.IEnumerator CoStartSong(float delay)
        {
            yield return new WaitForSeconds(delay);
            SongSelectBridge.StartSongNow();
        }
    }
}
