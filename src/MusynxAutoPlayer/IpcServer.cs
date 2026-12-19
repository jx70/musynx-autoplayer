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

        // ---- 主线程命令队列：LIST/PLAY 需要调 Unity API（FindObjectOfType / 反射 / 协程），
        //      只能在主线程执行。IPC 线程把它们入队，Plugin.Update 每帧 DrainQueue 消费。----
        private sealed class Pending
        {
            public string Op;
            public string Arg;      // PLAY 时是 RealName；LIST 时为空
            public string Result;
            public readonly System.Threading.ManualResetEvent Done = new System.Threading.ManualResetEvent(false);
        }
        private static readonly System.Collections.Generic.Queue<Pending> pendingQueue =
            new System.Collections.Generic.Queue<Pending>();
        private static readonly object queueLock = new object();

        /// <summary>主线程每帧调用：消费待执行的 LIST/PLAY 命令。</summary>
        public static void DrainQueue()
        {
            System.Collections.Generic.List<Pending> batch = null;
            lock (queueLock)
            {
                if (pendingQueue.Count > 0)
                {
                    batch = new System.Collections.Generic.List<Pending>(pendingQueue);
                    pendingQueue.Clear();
                }
            }
            if (batch == null) return;
            foreach (Pending p in batch)
            {
                p.Result = SongSelectBridge.HandleMainThread(p.Op, p.Arg);
                p.Done.Set();
            }
        }

        private static string EnqueueAndWait(string op, string arg)
        {
            Pending p = new Pending { Op = op, Arg = arg };
            lock (queueLock) pendingQueue.Enqueue(p);
            if (!p.Done.WaitOne(8000)) return "ERR timeout waiting main thread";
            return p.Result;
        }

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
                         + " target=" + Plugin.TargetScore.Value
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
                    if (key == "target" || key == "targetscore")
                    {
                        int t;
                        if (!int.TryParse(val, out t)) return "ERR target must be integer";
                        if (t < 0 || t > 12500) return "ERR target out of range 0..12500";
                        Plugin.TargetScore.Value = t;
                        Plugin.Log.LogInfo("TargetScore " + t + " (via launcher)");
                        return "OK target=" + t;
                    }
                    return "ERR unknown key " + key;
                case "RESETSTATS":
                    AutoplayScheduler.ResetStats();
                    return "OK";
                case "LIST":
                    return EnqueueAndWait("LIST", "");
                case "PLAY":
                    if (parts.Length < 2) return "ERR usage: PLAY <songId>";
                    return EnqueueAndWait("PLAY", parts[1]);
                case "QUIT":
                    return "BYE";
                default:
                    return "ERR unknown " + op;
            }
        }

        private static string B(bool b) { return b ? "1" : "0"; }
    }
}
