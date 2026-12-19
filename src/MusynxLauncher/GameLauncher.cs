using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MusynxLauncher
{
    /// <summary>
    /// 启动游戏：先经 Steam（steam://rungameid/952040）；等待游戏进程出现（最多 2 分钟），
    /// 没出现则回退为直接运行游戏程序。进程出现后，按需自动点掉 Unity 2017 的 "MUSYNX Configuration" 窗口（最多再等 40 秒）。
    /// </summary>
    public static class GameLauncher
    {
        public const string SteamScheme = "steam://rungameid/952040";
        public const string ProcessName = "MUSYNX";
        public const string ConfigWindowTitle = "MUSYNX Configuration";
        public const string PlayButtonText = "Play!";
        public static readonly TimeSpan ProcessWait = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan ConfigWait = TimeSpan.FromSeconds(40);

        /// <summary>返回 true 表示游戏进程已出现。status 用于向界面汇报进度。</summary>
        public static async Task<bool> LaunchAsync(string gameDir, bool autoSkipConfig, Action<string> status)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) gameDir = @"E:\SteamLibrary\steamapps\common\MUSYNX";
            string exe = Path.Combine(gameDir, ProcessName + ".exe");

            if (!IsRunning())
            {
                status("正在经 Steam 启动…");
                try { Process.Start(new ProcessStartInfo(SteamScheme) { UseShellExecute = true }); }
                catch { }

                if (!await WaitProcessAsync(ProcessWait))
                {
                    status("Steam 未能启动游戏，改为直接运行…");
                    if (!File.Exists(exe)) return false;
                    try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = gameDir, UseShellExecute = true }); }
                    catch { return false; }
                    if (!await WaitProcessAsync(TimeSpan.FromSeconds(20))) return false;
                }
            }

            if (autoSkipConfig)
                await ClickConfigAsync(status);
            else
                status("游戏已启动；配置窗口留给你手动处理。");
            return true;
        }

        public static bool IsRunning() => Process.GetProcessesByName(ProcessName).Length > 0;

        private static async Task<bool> WaitProcessAsync(TimeSpan timeout)
        {
            DateTime until = DateTime.Now + timeout;
            while (DateTime.Now < until)
            {
                if (IsRunning()) return true;
                await Task.Delay(500);
            }
            return false;
        }

        /// <summary>等待配置窗口出现并点击 Play!。返回 false 表示未能自动点击。</summary>
        private static async Task<bool> ClickConfigAsync(Action<string> status)
        {
            status("等待游戏配置窗口…");
            IntPtr win = IntPtr.Zero;
            DateTime until = DateTime.Now + ConfigWait;
            while (DateTime.Now < until && win == IntPtr.Zero)
            {
                win = FindWindow(null, ConfigWindowTitle);
                if (win == IntPtr.Zero) await Task.Delay(500);
            }
            if (win == IntPtr.Zero)
            {
                status("未能自动点 Play：请在游戏配置窗口手动点 Play!");
                return false;
            }
            IntPtr play = FindWindowEx(win, IntPtr.Zero, null, PlayButtonText);
            if (play == IntPtr.Zero)
            {
                status("未能自动点 Play：请在游戏配置窗口手动点 Play!");
                return false;
            }
            SendMessage(play, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            status("已自动跳过配置窗口，等待插件连接…");
            return true;
        }

        private const int BM_CLICK = 0x00F5;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    }
}
