using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MusynxAutoPlayer
{
    /// <summary>
    /// 与 GUI 启动器的本机通信。TCP 127.0.0.1 + 行协议（Unity 2017 的 Mono profile 不一定带 System.IO.Pipes，
    /// 所以用 TCP）。GUI 为客户端，每行一条命令，服务端每条回一行。
    /// 命令：PING | STATUS | SET enabled=0|1 | SET upload=0|1 | RESETSTATS | QUIT
    /// </summary>
    public static class IpcServer
    {
        public static bool Running { get; private set; }
        private static TcpListener listener;

        public static void Start(int port)
        {
            if (Running) return;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("IPC listen failed on port " + port + ": " + e.Message);
                return;
            }
            Running = true;
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Name = "MusynxAutoPlayer.IPC";
            t.Start();
            Plugin.Log.LogInfo("IPC listening on 127.0.0.1:" + port);
        }

        private static void AcceptLoop()
        {
            while (Running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { break; }
                Thread t = new Thread(Serve);
                t.IsBackground = true;
                t.Start(c);
            }
        }

        private static void Serve(object state)
        {
            TcpClient c = (TcpClient)state;
            try
            {
                using (c)
                {
                    NetworkStream ns = c.GetStream();
                    ns.ReadTimeout = 3600000;
                    StreamReader reader = new StreamReader(ns, Encoding.UTF8);
                    StreamWriter writer = new StreamWriter(ns, new UTF8Encoding(false));
                    writer.AutoFlush = true;
                    writer.WriteLine("OK MUSYNX-AUTOPLAYER " + Plugin.Version);
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string resp = Handle(line.Trim());
                        writer.WriteLine(resp);
                        if (resp == "BYE") break;
                    }
                }
            }
            catch { }
        }

        private static string Handle(string cmd)
        {
            if (cmd.Length == 0) return "ERR empty";
            string[] parts = cmd.Split(new char[] { ' ', '=' }, 3, StringSplitOptions.RemoveEmptyEntries);
            string op = parts[0].ToUpperInvariant();
            switch (op)
            {
                case "PING":
                    return "OK pong";
                case "STATUS":
                    return "OK enabled=" + B(Plugin.Enabled.Value)
                         + " upload=" + B(Plugin.UploadLeaderboard.Value)
                         + " playing=" + B(AutoplayScheduler.Status == "playing")
                         + " status=" + AutoplayScheduler.Status
                         + " player=" + AutoplayScheduler.Bridge.PlayerTypeName
                         + " ticks=" + AutoplayScheduler.LastPlayTicks
                         + " " + AutoplayScheduler.Stats();
                case "SET":
                    if (parts.Length < 3) return "ERR usage: SET key=value";
                    string key = parts[1].ToLowerInvariant();
                    string val = parts[2].ToLowerInvariant();
                    bool flag = val == "1" || val == "true" || val == "on" || val == "yes";
                    if (key == "enabled" || key == "autoplay")
                    {
                        Plugin.Enabled.Value = flag;
                        Plugin.Log.LogInfo("Autoplay " + (flag ? "ON" : "OFF") + " (via launcher)");
                        return "OK enabled=" + B(flag);
                    }
                    if (key == "upload" || key == "leaderboard")
                    {
                        Plugin.UploadLeaderboard.Value = flag;
                        Plugin.Log.LogInfo("UploadLeaderboard " + (flag ? "ON" : "OFF") + " (via launcher)");
                        return "OK upload=" + B(flag);
                    }
                    return "ERR unknown key " + key;
                case "RESETSTATS":
                    AutoplayScheduler.ResetStats();
                    return "OK";
                case "QUIT":
                    return "BYE";
                default:
                    return "ERR unknown " + op;
            }
        }

        private static string B(bool b) { return b ? "1" : "0"; }
    }
}
