using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexLink
{
    // Only exact Store package paths in our interactive session qualify.
    internal sealed class Snapshot
    {
        internal string Text = "未确认 · 连接表不可用";
        internal bool Hit;
        internal int[] Ports = new int[0];
        internal bool Readable;
        internal bool OldListening;

        private static Dictionary<int,long> Clients(string image)
        {
            var map = new Dictionary<int,long>();
            string cli = Path.Combine(Path.GetDirectoryName(image),"resources","codex.exe");
            int session;
            using (var me = Process.GetCurrentProcess()) session = me.SessionId;
            foreach (string name in new[]{"ChatGPT","codex"})
            foreach (var p in Process.GetProcessesByName(name))
            using (p)
            {
                try
                {
                    if (p.SessionId != session) continue;
                    string path = p.MainModule.FileName;
                    if (String.Equals(image,path,StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(cli,path,StringComparison.OrdinalIgnoreCase))
                        map[p.Id] = p.StartTime.ToFileTimeUtc();
                }
                catch (Exception) { /* inaccessible or already exited */ }
            }
            return map;
        }

        internal static long Before(string image)
        {
            try
            {
                var previous = Clients(image);
                Read(image, null, 0, 0);
                return Math.Max(DateTime.UtcNow.ToFileTimeUtc(),previous.Values.DefaultIfEmpty().Max());
            }
            catch (Exception) { return long.MaxValue; }
        }

        internal static Snapshot Read(string image, Proxy.Route expected, long since, int oldPort)
        {
            var shot = new Snapshot();
            try
            {
                var clients = Clients(image);
                var routes = expected == null ? Proxy.Passive() : new[]{expected};
                var bytes = Proxy.ListenerTable(5); // TCP_TABLE_OWNER_PID_ALL, IPv4
                int count = BitConverter.ToInt32(bytes,0);
                if (count < 0 || count > (bytes.Length-4)/24) return shot;
                var listeners = new HashSet<long>();
                var local = new List<int>();
                bool pending = false;
                for (int i=0; i<count; i++)
                {
                    int n=4+i*24, state=BitConverter.ToInt32(bytes,n), pid=BitConverter.ToInt32(bytes,n+20);
                    if (state==2)
                    {
                        uint ip=BitConverter.ToUInt32(bytes,n+4);
                        if (ip!=0 && ip!=0x0100007f) continue;
                        int port=bytes[n+8]*256+bytes[n+9];
                        listeners.Add(((long)pid<<16)+port);
                        if (port==oldPort) shot.OldListening=true;
                        continue;
                    }
                    long birth;
                    if (!clients.TryGetValue(pid,out birth) || birth<=since) continue;
                    uint remote=BitConverter.ToUInt32(bytes,n+12);
                    if (state==5 && remote==0x0100007f) local.Add(bytes[n+16]*256+bytes[n+17]);
                    if (state==3 && (remote&255)!=127) pending=true;
                }
                shot.Readable=true;
                shot.Ports=routes.Where(r=>listeners.Contains(((long)r.Pid<<16)+r.Port))
                    .Select(r=>r.Port).Distinct().ToArray();
                foreach(var route in routes.Where(r=>local.Contains(r.Port) && shot.Ports.Contains(r.Port)))
                {
                    route.Validate();
                    shot.Hit=true;
                    shot.Text=(expected==null ? "已观察到应用连接候选入口 · " : "已观察到应用连接指定入口 · ")+route.Port;
                    return shot;
                }
                shot.Text=expected!=null && shot.Ports.Length==0 ? "入口异常 · 原监听已变化" :
                    pending ? "E104 · 观察到非回环连接尝试，用途未确认" :
                    "暂未确认 · 未捕获匹配连接";
            }
            catch (Exception) { shot.Text="暂未确认 · 入口变化或读取受限"; }
            return shot;
        }

        internal static string Status(NetworkStatus s)
        {
            switch(s)
            {
                case NetworkStatus.Ready: return "HTTP 101 · 握手成功";
                case NetworkStatus.Forbidden: return "E201 · HTTP 403，核查访问策略";
                case NetworkStatus.Unauthorized: return "E202 · HTTP 401，核查登录";
                case NetworkStatus.Timeout: return "E301 · 预检超时";
                case NetworkStatus.Failed: return "预检未通过";
                default: return "预检未确认";
            }
        }

        internal static void Observe(string image, Proxy.Route route, long since, NetworkStatus status)
        {
            try
            {
                var start=DateTimeOffset.Now;
                var watch=Stopwatch.StartNew();
                var last=new Snapshot();
                for(int i=0;i<30 && watch.ElapsedMilliseconds<15000;i++)
                {
                    last=Read(image,route,since,0);
                    if(last.Hit || (last.Readable && last.Ports.Length==0)) break;
                    Thread.Sleep(500);
                }
                bool saved=Journal.Save("launch",route.Port,start.ToString("HH:mm:ss zzz")+"  启动端口 "+route.Port+
                    "  "+Status(status)+Environment.NewLine+last.Text);
                ProbeNotice.Summary(last.Text+(saved?"":" · 未保存"));
            }
            catch (Exception) { /* Diagnostics must never retry a successful launch. */ }
        }
    }
}
