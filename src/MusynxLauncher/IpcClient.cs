using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MusynxLauncher
{
    /// <summary>与游戏内插件的行协议 TCP 客户端（127.0.0.1:47991）。</summary>
    public sealed class IpcClient : IDisposable
    {
        public const int DefaultPort = 47991;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private TcpClient tcp;
        private StreamReader reader;
        private StreamWriter writer;

        public bool Connected => tcp != null && tcp.Connected && reader != null;

        public async Task ConnectAsync()
        {
            Close();
            var t = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
            await t.ConnectAsync("127.0.0.1", DefaultPort, cts.Token);
            var ns = t.GetStream();
            ns.ReadTimeout = 3000;
            reader = new StreamReader(ns);
            writer = new StreamWriter(ns) { AutoFlush = true, NewLine = "\n" };
            await reader.ReadLineAsync(); // banner: OK MUSYNX-AUTOPLAYER x.y.z
            tcp = t;
        }

        /// <summary>发送一条命令并等待一行响应；连接断开时抛异常。</summary>
        public async Task<string> SendAsync(string cmd)
        {
            await gate.WaitAsync();
            try
            {
                if (!Connected) throw new IOException("not connected");
                await writer.WriteLineAsync(cmd);
                var resp = await reader.ReadLineAsync();
                if (resp == null) throw new IOException("closed");
                return resp;
            }
            finally { gate.Release(); }
        }

        public void Close()
        {
            try { tcp?.Close(); } catch { }
            tcp = null; reader = null; writer = null;
        }

        /// <summary>解析 "OK k=v k=v ..." 为字典。</summary>
        public static Dictionary<string, string> Parse(string resp)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in resp.Split(' '))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
            return d;
        }

        public void Dispose() => Close();
    }
}
