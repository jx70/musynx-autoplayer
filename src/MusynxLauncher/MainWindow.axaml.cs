using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace MusynxLauncher
{
    public partial class MainWindow : Window
    {
        private readonly IpcClient ipc = new IpcClient();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private bool syncing;

        private sealed class Settings
        {
            public string GameDir { get; set; } = @"E:\SteamLibrary\steamapps\common\MUSYNX";
            public bool AutoSkipConfig { get; set; } = true;
        }

        private static readonly string SettingsPath = Path.Combine(
            AppContext.BaseDirectory, "launcher.json");
        private bool loading = true;

        public MainWindow()
        {
            InitializeComponent();

            Settings s = LoadSettings();
            GameDirBox.Text = s.GameDir;
            SkipConfigCheck.IsChecked = s.AutoSkipConfig;
            ButtonFilter.SelectedIndex = 0;
            DifficultyFilter.SelectedIndex = 0;
            loading = false;

            timer.Tick += async (_, _) => await PollAsync();
            timer.Start();
            _ = PollAsync();
        }

        private static Settings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                    return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings();
            }
            catch { }
            return new Settings();
        }

        private void SaveSettings()
        {
            try
            {
                File.WriteAllText(SettingsPath,
                    JsonSerializer.Serialize(new Settings
                    {
                        GameDir = GameDirBox.Text?.Trim() ?? "",
                        AutoSkipConfig = SkipConfigCheck.IsChecked == true
                    },
                        new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private void SetStatus(string text) => Dispatcher.UIThread.Post(() => ConnText.Text = text);

        private void OnSkipConfigChanged(object sender, RoutedEventArgs e)
        {
            if (!loading) SaveSettings();
        }

        // ---------- 控件事件 ----------

        private async void OnAutoPlayChanged(object sender, RoutedEventArgs e)
        {
            if (syncing) return;
            var cb = (ToggleSwitch)sender;
            await SetAsync("SET enabled=" + (cb.IsChecked == true ? "1" : "0"), "自动打歌");
        }

        private async void OnUploadChanged(object sender, RoutedEventArgs e)
        {
            if (syncing) return;
            var cb = (CheckBox)sender;
            await SetAsync("SET upload=" + (cb.IsChecked == true ? "1" : "0"), "排行榜上传");
        }

        private async void OnTargetChanged(object sender, NumericUpDownValueChangedEventArgs e)
        {
            if (syncing || e.NewValue == null) return;
            int target = (int)Math.Round(e.NewValue.Value * 100m);   // 百分比 -> syncNumber(×100)
            await SetAsync("SET target=" + target, "目标得分");
        }

        /// <summary>发送设置命令；未连接时不抛异常（避免 async void 崩溃），改为提示。</summary>
        private async Task SetAsync(string cmd, string what)
        {
            if (!ipc.Connected)
            {
                ConnText.Text = $"未连接到游戏，「{what}」设置未生效；连上后请再切换一次。";
                return;
            }
            try
            {
                string resp = await ipc.SendAsync(cmd);
                if (resp == null || !resp.StartsWith("OK"))
                    ConnText.Text = $"「{what}」设置失败：{resp ?? "无响应"}";
            }
            catch (Exception ex)
            {
                ipc.Close();
                ConnText.Text = $"「{what}」设置失败（连接已断开）：{ex.Message}";
            }
        }

        private async void OnBrowse(object sender, RoutedEventArgs e)
        {
            var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择 MUSYNX 游戏目录",
                AllowMultiple = false
            });
            if (dirs.Count > 0) GameDirBox.Text = dirs[0].Path.LocalPath;
        }

        private void OnSaveDir(object sender, RoutedEventArgs e) => SaveSettings();

        // ---------- 选歌 ----------

        private readonly List<SongEntry> allSongs = new List<SongEntry>();
        private readonly List<SongEntry> filteredSongs = new List<SongEntry>();
        private bool playingLaunchBusy;

        private void OnRefreshSongs(object sender, RoutedEventArgs e) => LoadSongsFromDisk();

        /// <summary>离线读 SongScoreLog.txt 得到全部曲目（无需启动游戏）。</summary>
        private void LoadSongsFromDisk()
        {
            allSongs.Clear();
            string dir = GameDirBox.Text?.Trim();
            if (string.IsNullOrEmpty(dir)) dir = @"E:\SteamLibrary\steamapps\common\MUSYNX";
            string path = Path.Combine(dir, "MUSYNX_Data", "SongScoreLog.txt");
            if (!File.Exists(path)) { ConnText.Text = "找不到曲目表：" + path; return; }
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("SongId") || line.Contains("songCount")) continue;
                    string[] f = line.Split(',');
                    if (f.Length < 2) continue;
                    int songId;
                    if (!int.TryParse(f[0], out songId)) continue;
                    string realName = f[1];
                    string name = Regex.Replace(realName, "(4T|6T)(easy|hard|in)$", "");
                    int tail = songId % 100;
                    string button = (tail >= 10) ? "6K" : "4K";
                    string diff = tail % 10 == 1 ? "easy" : tail % 10 == 2 ? "hard" : tail % 10 == 3 ? "in" : "?";
                    allSongs.Add(new SongEntry
                    {
                        SongId = songId,
                        RealName = realName,
                        DisplayName = name,
                        HardMode = diff,
                        Button = button
                    });
                }
                ApplySongFilter();
                ConnText.Text = $"已载入 {allSongs.Count} 首曲目。";
            }
            catch (Exception ex) { ConnText.Text = "读取曲目表失败：" + ex.Message; }
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplySongFilter();

        private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => ApplySongFilter();

        private void ApplySongFilter()
        {
            string q = SearchBox.Text?.Trim() ?? "";
            string btn = ButtonFilter.SelectedIndex == 1 ? "4K" : ButtonFilter.SelectedIndex == 2 ? "6K" : "";
            string diff = DifficultyFilter.SelectedIndex == 1 ? "easy"
                        : DifficultyFilter.SelectedIndex == 2 ? "hard"
                        : DifficultyFilter.SelectedIndex == 3 ? "in" : "";

            filteredSongs.Clear();
            SongListBox.Items.Clear();
            foreach (SongEntry s in allSongs)
            {
                bool ok = (q.Length == 0 || s.DisplayName.Contains(q) || s.RealName.Contains(q))
                       && (btn.Length == 0 || s.Button == btn)
                       && (diff.Length == 0 || s.HardMode == diff);
                if (ok)
                {
                    filteredSongs.Add(s);
                    SongListBox.Items.Add($"{s.DisplayName}  [{s.Button} {s.HardMode.ToUpperInvariant()}]");
                }
            }
        }

        private async void OnPlaySong(object sender, RoutedEventArgs e)
        {
            int idx = SongListBox.SelectedIndex;
            if (idx < 0 || idx >= filteredSongs.Count) { ConnText.Text = "请先在列表里选择一首歌。"; return; }
            if (playingLaunchBusy) { ConnText.Text = "正在启动，请稍候…"; return; }
            playingLaunchBusy = true;
            try
            {
                int songId = filteredSongs[idx].SongId;
                string display = filteredSongs[idx].DisplayName;

                // 1. 启动游戏（已在运行则跳过）
                if (!GameLauncher.IsRunning())
                {
                    SaveSettings();
                    ConnText.Text = "正在启动游戏…";
                    bool ok = await GameLauncher.LaunchAsync(GameDirBox.Text?.Trim(), SkipConfigCheck.IsChecked == true, SetStatus);
                    if (!ok) { ConnText.Text = "启动失败，请检查游戏目录。"; return; }
                }

                // 2. 等插件连接
                ConnText.Text = "等待插件连接…";
                for (int i = 0; i < 60 && !ipc.Connected; i++)
                {
                    try { await ipc.ConnectAsync(); } catch { }
                    if (!ipc.Connected) await Task.Delay(500);
                }
                if (!ipc.Connected) { ConnText.Text = "插件未连接（超时）。"; return; }

                // 3. 一键播放（插件自动切选歌场景、跳转、开打）
                string resp = await ipc.PlayBySongIdAsync(songId);
                ConnText.Text = resp != null && resp.StartsWith("OK")
                    ? $"已提交：{display}（游戏正在进入谱面，勿重复点击）"
                    : "播放失败：" + (resp ?? "无响应");
            }
            catch (Exception ex) { ConnText.Text = "播放失败：" + ex.Message; }
            finally { playingLaunchBusy = false; }
        }

        private async void OnLaunch(object sender, RoutedEventArgs e)
        {
            SaveSettings();
            bool ok = await GameLauncher.LaunchAsync(GameDirBox.Text?.Trim(), SkipConfigCheck.IsChecked == true, SetStatus);
            if (!ok) SetStatus("启动失败，请检查游戏目录（需要能找到 MUSYNX.exe）。");
        }

        // ---------- 轮询 ----------

        private async Task PollAsync()
        {
            if (!ipc.Connected)
            {
                try { await ipc.ConnectAsync(); }
                catch { }
            }

            if (!ipc.Connected)
            {
                ConnDot.Fill = Brushes.Red;
                string t = ConnText.Text ?? "";
                // 启动过程中的进度/提示由启动逻辑维护，未连接时不要覆盖它们
                bool busy = t.StartsWith("未连接") || t.Contains("正在") || t.Contains("等待") || t.Contains("未能") || t.Contains("手动") || t.Contains("启动失败");
                if (!busy) ConnText.Text = "未连接到游戏（启动游戏后自动连接）";
                return;
            }

            string resp;
            try { resp = await ipc.SendAsync("STATUS"); }
            catch { ipc.Close(); return; }
            if (resp == null || !resp.StartsWith("OK")) { ipc.Close(); return; }

            var kv = IpcClient.Parse(resp);
            bool playing = kv.TryGetValue("playing", out var p) && p == "1";
            ConnDot.Fill = playing ? Brushes.Green : Brushes.Orange;
            ConnText.Text = playing ? "已连接 · 正在自动打" : "已连接 · 待机（等待进入谱面）";

            syncing = true;
            if (kv.TryGetValue("enabled", out var en))
                AutoPlaySwitch.IsChecked = en == "1";
            if (kv.TryGetValue("upload", out var up))
                UploadCheck.IsChecked = up == "1";
            // 输入框只在用户没有聚焦编辑时才同步，避免轮询覆盖正在输入/调值的输入
            if (!TargetUpDown.IsFocused && kv.TryGetValue("target", out var tgt) && int.TryParse(tgt, out var tgtVal))
                TargetUpDown.Value = tgtVal / 100.0m;
            syncing = false;

            string status = kv.TryGetValue("status", out var st) ? st : "?";
            string player = kv.TryGetValue("player", out var pl) ? pl : "?";
            StatusText.Text = $"状态：{status}    皮肤：{player}";
            StatsText.Text = $"音符 {Get(kv, "notes")}（结算界面显示 {Get(kv, "combo")}）   EX {Get(kv, "ex")} · EXACT {Get(kv, "exact")} · GREAT {Get(kv, "great")} · RIGHT {Get(kv, "right")} · MISS {Get(kv, "miss")}";
        }

        private static string Get(Dictionary<string, string> kv, string k)
            => kv.TryGetValue(k, out var v) ? v : "0";
    }
}
