using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MusynxInstaller
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
        }
    }

    class InstallerForm : Form
    {
        private TextBox dirBox;
        private TextBox guiBox;
        private Label status;
        private Button installBtn;

        public InstallerForm()
        {
            Text = "MUSYNX AutoPlayer 一键安装";
            Width = 660;
            Height = 280;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;

            var lbl = new Label { Text = "游戏目录：", Left = 16, Top = 22, Width = 78, Height = 24 };
            dirBox = new TextBox { Left = 96, Top = 18, Width = 450, Height = 26, Text = DetectGameDir() };
            var browse = new Button { Text = "浏览…", Left = 556, Top = 16, Width = 86, Height = 30 };
            browse.Click += delegate { Browse(dirBox, "选择 MUSYNX 游戏目录（含 MUSYNX_Data 的那一层）"); };

            var guiLbl = new Label { Text = "GUI 安装到：", Left = 16, Top = 62, Width = 78, Height = 24 };
            guiBox = new TextBox { Left = 96, Top = 58, Width = 450, Height = 26, Text = DetectGuiDir() };
            var guiBrowse = new Button { Text = "浏览…", Left = 556, Top = 56, Width = 86, Height = 30 };
            guiBrowse.Click += delegate { Browse(guiBox, "选择 GUI 启动器的安装目录"); };

            status = new Label
            {
                Text = "就绪。请确认游戏目录与 GUI 安装位置后点击「一键安装」。",
                Left = 16, Top = 100, Width = 626, Height = 42,
                ForeColor = Color.FromArgb(0x40, 0x40, 0x40)
            };

            installBtn = new Button { Text = "一键安装", Left = 16, Top = 156, Width = 130, Height = 40 };
            installBtn.Click += delegate { Install(); };

            Controls.Add(lbl);
            Controls.Add(dirBox);
            Controls.Add(browse);
            Controls.Add(guiLbl);
            Controls.Add(guiBox);
            Controls.Add(guiBrowse);
            Controls.Add(status);
            Controls.Add(installBtn);
        }

        private static string DetectGameDir()
        {
            string[] candidates = new string[] {
                @"E:\SteamLibrary\steamapps\common\MUSYNX",
                @"D:\SteamLibrary\steamapps\common\MUSYNX",
                @"C:\Program Files (x86)\Steam\steamapps\common\MUSYNX",
                @"C:\Program Files\Steam\steamapps\common\MUSYNX"
            };
            foreach (string c in candidates)
                if (IsGameDir(c)) return c;

            try
            {
                string steam = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
                if (string.IsNullOrEmpty(steam))
                    steam = Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Valve\Steam", "SteamPath", null) as string;
                if (!string.IsNullOrEmpty(steam))
                {
                    string p = Path.Combine(steam, "steamapps", "common", "MUSYNX");
                    if (IsGameDir(p)) return p;
                }
            }
            catch { }

            return "";
        }

        private static bool IsGameDir(string dir)
        {
            return !string.IsNullOrEmpty(dir)
                && File.Exists(Path.Combine(dir, "MUSYNX_Data", "Managed", "Assembly-CSharp.dll"));
        }

        private static bool IsSubPathOf(string child, string parent)
        {
            string c = Path.GetFullPath(child).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string p = Path.GetFullPath(parent).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        private static string DetectGuiDir()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MUSYNX AutoPlayer");
        }

        private void Browse(TextBox box, string description)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = description;
                if (!string.IsNullOrEmpty(box.Text) && Directory.Exists(box.Text))
                    d.SelectedPath = box.Text;
                if (d.ShowDialog(this) == DialogResult.OK)
                    box.Text = d.SelectedPath;
            }
        }

        private void SetStatus(string text)
        {
            status.Text = text;
            status.Refresh();
        }

        private void Install()
        {
            string game = dirBox.Text.Trim().TrimEnd('\\', '/');
            if (!IsGameDir(game))
            {
                MessageBox.Show(this, "游戏目录不正确：找不到 MUSYNX_Data\\Managed\\Assembly-CSharp.dll。\n请重新选择。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string guiDir = guiBox.Text.Trim().TrimEnd('\\', '/');
            if (string.IsNullOrEmpty(guiDir))
            {
                MessageBox.Show(this, "请选择 GUI 安装位置。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (IsSubPathOf(guiDir, game))
            {
                MessageBox.Show(this, "GUI 安装位置不能在游戏目录内部（游戏更新时可能被覆盖）。\n请选一个游戏目录之外的位置。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            installBtn.Enabled = false;
            string tmp = Path.Combine(Path.GetTempPath(), "musynx_setup_" + Guid.NewGuid().ToString("N"));
            try
            {
                SetStatus("正在关闭游戏进程…");
                foreach (Process p in Process.GetProcessesByName("MUSYNX"))
                {
                    try { p.Kill(); p.WaitForExit(4000); }
                    catch { }
                }

                SetStatus("正在释放安装文件…");
                Directory.CreateDirectory(tmp);
                string zip = Path.Combine(tmp, "payload.zip");
                using (Stream rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
                {
                    if (rs == null) throw new Exception("安装器缺少内嵌资源 Payload");
                    using (FileStream fs = File.Create(zip)) rs.CopyTo(fs);
                }
                ZipFile.ExtractToDirectory(zip, tmp);

                SetStatus("正在安装 BepInEx…");
                CopyDir(Path.Combine(tmp, "bepinex"), game);

                SetStatus("正在安装自动打歌插件…");
                string pluginDir = Path.Combine(game, "BepInEx", "plugins");
                Directory.CreateDirectory(pluginDir);
                File.Copy(Path.Combine(tmp, "plugin", "MusynxAutoPlayer.dll"),
                          Path.Combine(pluginDir, "MusynxAutoPlayer.dll"), true);

                SetStatus("正在安装启动器 GUI…");
                string appDir = guiDir;
                CopyDir(Path.Combine(tmp, "gui"), appDir);
                string launcherCfg = "{\n  \"GameDir\": " + JsonString(game) + ",\n  \"AutoSkipConfig\": true\n}\n";
                File.WriteAllText(Path.Combine(appDir, "launcher.json"), launcherCfg);

                SetStatus("正在创建桌面快捷方式…");
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktop, "MUSYNX AutoPlayer.lnk"),
                    Path.Combine(appDir, "MusynxLauncher.exe"), appDir,
                    Path.Combine(appDir, "MusynxLauncher.exe"));

                SetStatus("安装完成！");
                if (MessageBox.Show(this,
                        "安装完成！\n\n插件：" + pluginDir + "\\MusynxAutoPlayer.dll\n启动器：" + appDir +
                        "\n\n是否立即启动启动器？", "完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information)
                    == DialogResult.Yes)
                {
                    Process.Start(Path.Combine(appDir, "MusynxLauncher.exe"));
                }
            }
            catch (Exception ex)
            {
                SetStatus("安装失败：" + ex.Message);
                MessageBox.Show(this, "安装失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                installBtn.Enabled = true;
                try { Directory.Delete(tmp, true); }
                catch { }
            }
        }

        private static void CopyDir(string src, string dst)
        {
            if (!Directory.Exists(src)) throw new DirectoryNotFoundException("缺少安装文件：" + src);
            Directory.CreateDirectory(dst);

            foreach (string f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);

            foreach (string d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private static string JsonString(string s)
        {
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static void CreateShortcut(string lnk, string target, string workDir, string icon)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type sct = sc.GetType();
                sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                sct.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icon + ",0" });
                sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "同步音律喵赛克自动打歌器" });
                sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }
    }
}
