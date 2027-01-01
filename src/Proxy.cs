using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;

namespace CodexLink
{
    internal static class Proxy
    {
        private const string NoProxy =
            "未找到可用的本机代理。请开启客户端的本机 HTTP 或混合端口，检查节点是否可用。其他客户端可开启本机系统代理。";
        private const string Unsupported =
            "无法确认当前系统代理。专用入口需要由受支持的客户端提供本机 HTTP 或混合代理。请检查代理客户端后重试。";
        private const string Conflict =
            "检测到多个不同的代理入口。请确认当前使用的代理客户端和系统代理设置一致，再重新打开专用入口。";

        private static readonly HashSet<string> VergeCores = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase) { "verge-mihomo", "verge-mihomo-alpha" };
        private static readonly HashSet<string> SystemCores = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            "mihomo", "mihomo-alpha", "clash", "clash-meta", "clash-win64",
            "clash-win64-meta", "sing-box", "xray", "v2ray", "v2rayN", "Hiddify",
            "nekobox_core", "nekoray_core", "privoxy", "hiddify-core", "hiddify-service", "sing-box-client",
            "nekobox", "nekoray", "xray-core", "v2ray-core", "clash-rs", "mihomo-party", "clash-verge"
        };

        internal sealed class Route
        {
            internal readonly int Port, Pid, SystemSetting;
            internal readonly string Owner;
            private readonly long created;
            internal Route(int port, int pid, string owner, int system, long started = 0)
            {
                created = started;
                Port = port; Pid = pid; Owner = owner; SystemSetting = system;
            }
            internal string Url { get { return "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture); } }
            internal string Label { get { return Owner + "   ·   " + Port; } }
            internal bool Matches(Route other)
            {
                return other != null && Port == other.Port && Pid == other.Pid &&
                    SystemSetting == other.SystemSetting && Owner == other.Owner && created == other.created;
            }
            internal void Validate()
            {
                var current = Listeners(ListenerTable(), SystemPort()).FirstOrDefault(c => c.Port == Port);
                if (!Matches(current))
                    throw new InvalidOperationException("代理入口或监听进程已变化，请重新打开专用图标。");
            }
        }

        internal static bool Known(string name)
        {
            return SystemCores.Contains(name) || VergeCores.Contains(name);
        }

        internal static Route Discover(Func<Route[],Route> pick = null)
        {
            try
            {
                int system = SystemPort();
                var routes = Listeners(ListenerTable(), system);
                int verge = system == 0 && routes.Any(x => VergeCores.Contains(x.Owner)) ? VergePort() : 0;
                var route = Select(routes, system, verge, Handshake, pick ?? Pick);
                if (route != null) route.Validate();
                return route;
            }
            catch (Exception ex) when (ex is IOException || ex is SecurityException ||
                                       ex is UnauthorizedAccessException || ex is Win32Exception)
            {
                throw new InvalidOperationException("无法读取本机代理状态。请检查代理客户端是否正常运行，再重试。", ex);
            }
        }

        internal static Route Select(Route[] routes, int system, int verge,
                                     Func<int, bool> handshake, Func<Route[], Route> pick)
        {
            if (system != 0)
            {
                var selected = routes.FirstOrDefault(r => r.Port == system);
                if (selected != null)
                {
                    if (!Known(selected.Owner) && pick(new[] {selected}) == null) return null;
                    if (handshake(system)) return selected;
                }
            }

            var candidates = routes.Where(r => r.Port != system && Known(r.Owner)).OrderBy(r => r.Port).ToArray();
            if (candidates.Length > 16)
                throw new InvalidOperationException("候选端口过多，请在要使用的客户端开启系统代理后再试。");
            // Only known, locally listening cores are checked. Never iterate arbitrary ports.
            var valid = candidates.AsParallel().AsOrdered().WithDegreeOfParallelism(8)
                .Where(r => handshake(r.Port)).ToArray();
            if (valid.Length == 0) throw new InvalidOperationException(system == 0 ? NoProxy :
                "系统代理无法建立 HTTPS 隧道。请检查节点和 HTTP / 混合端口，确认本地代理无需密码。");
            if (system != 0) return pick(valid);
            if (valid.Length == 1) return valid[0];
            if (valid.All(r => VergeCores.Contains(r.Owner) && r.Pid == valid[0].Pid))
            {
                var configured = valid.FirstOrDefault(r => r.Port == verge);
                if (configured != null) return configured;
            }
            return pick(valid);
        }

        internal static Form Picker(Route[] choices)
        {
            bool single = choices.Length == 1;
            bool fallback = choices[0].SystemSetting != 0 && choices[0].SystemSetting != choices[0].Port;
            var form = new Form { Text = "CodexLink · 选择代理", StartPosition = FormStartPosition.CenterScreen,
                AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new System.Drawing.SizeF(96,96),
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowIcon = false, Font = System.Drawing.SystemFonts.MessageBoxFont,
                ClientSize = new System.Drawing.Size(436,194) };
            var msg = new Label { Left=18, Top=15, Width=400, Height=52, Text = fallback ?
                "系统代理不可用。是否为本次启动选择其他代理？\r\n不会修改系统设置。" : single ?
                "系统代理由未识别的程序提供。仅在信任该程序时继续。\r\n本次诊断和应用将使用下方入口。" :
                "发现多个可用的本机代理。请选择本次使用的入口。\r\n不会修改系统设置。" };
            var list = new ComboBox { Left=18, Top=74, Width=400, DropDownStyle=ComboBoxStyle.DropDownList,
                AccessibleName="本机代理入口" };
            foreach (var option in choices) list.Items.Add(option.Owner + "    127.0.0.1:" + option.Port + "    PID " + option.Pid);
            var use = new Button { Left=180, Top=133, Width=132, Height=36, Text="仅本次使用",
                Enabled=false, DialogResult=DialogResult.OK };
            var cancel = new Button { Left=322, Top=133, Width=96, Height=36, Text="取消", DialogResult=DialogResult.Cancel };
            list.SelectedIndexChanged += (o,e) => { use.Enabled = list.SelectedIndex >= 0; form.Tag = use.Enabled ? choices[list.SelectedIndex] : null; };
            if (single) list.SelectedIndex=0;
            form.Controls.AddRange(new Control[] {msg,list,use,cancel});
            form.AcceptButton=cancel; form.CancelButton=cancel; form.ActiveControl=cancel;
            return form;
        }

        internal static Route Pick(Route[] choices)
        {
            using (var form = Picker(choices))
                return form.ShowDialog() == DialogResult.OK ? (Route)form.Tag : null;
        }

        internal static bool Handshake(int port)
        {
            try
            {
                using (var client = new TcpClient(AddressFamily.InterNetwork))
                {
                    var start = Stopwatch.StartNew();
                    if (!client.ConnectAsync(IPAddress.Loopback, port).Wait(650)) return false;
                    client.SendTimeout = 600;
                    using (var stream = client.GetStream())
                    {
                        var request = Encoding.ASCII.GetBytes("CONNECT chatgpt.com:443 HTTP/1.1\r\nHost: chatgpt.com:443\r\n\r\n");
                        stream.Write(request,0,request.Length);
                        byte[] data = new byte[8192];
                        int n=0;
                        while (n<data.Length)
                        {
                            int left = 3500 - (int)start.ElapsedMilliseconds;
                            if (left<=0) return false;
                            stream.ReadTimeout=left;
                            int count=stream.Read(data,n,data.Length-n);
                            if(count==0) return false;
                            n+=count;
                            if(data[0]!='H') return false;
                            string head=Encoding.ASCII.GetString(data,0,n);
                            if(head.Contains("\r\n\r\n"))
                                return Regex.IsMatch(head, @"^HTTP/1\.[01] 200(?: [^\r\n]*)?\r\n");
                        }
                    }
                }
            }
            catch(Exception ex) when(ex is SocketException || ex is IOException || ex is AggregateException || ex is ObjectDisposedException)
            { return false; }
            return false;
        }

        private static int VergePort()
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(folder)) return 0;
            string path = Path.Combine(folder, "io.github.clash-verge-rev.clash-verge-rev", "verge.yaml");
            if (!File.Exists(path)) return 0;
            int port = 0;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                                             FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file))
            {
                if (file.Length > 4 * 1024 * 1024)
                    throw new InvalidOperationException("Clash Verge 设置文件过大，无法确认混合端口。");
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (!line.StartsWith("verge_mixed_port:", StringComparison.Ordinal)) continue;
                    if (port != 0) throw new InvalidOperationException(Conflict);
                    var match = Regex.Match(line, @"^verge_mixed_port:\s+([0-9]{1,5})\s*(?:#.*)?$");
                    if (!match.Success || !ushort.TryParse(match.Groups[1].Value, out ushort value) || value == 0)
                        throw new InvalidOperationException("无法确定 Clash Verge 的混合端口。请检查客户端设置。");
                    port = value;
                }
            }
            return port;
        }

        private static int SystemPort()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
            {
                if (key == null || !object.Equals(key.GetValue("ProxyEnable"), 1)) return 0;
                string server = key.GetValue("ProxyServer", null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if (string.IsNullOrWhiteSpace(server) || server.Length > 4096 || server.Contains("@"))
                    throw new InvalidOperationException(Unsupported);
                if (!server.Contains("=")) return LocalPort(server.Trim().TrimEnd(';'));

                int port = 0;
                foreach (string field in server.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(field)) continue;
                    int delimiter = field.IndexOf('=');
                    if (delimiter < 1) throw new InvalidOperationException(Unsupported);
                    string scheme = field.Substring(0, delimiter).Trim();
                    if (!scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                        !scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) continue;
                    int candidate = LocalPort(field.Substring(delimiter + 1).Trim());
                    if (port != 0 && port != candidate) throw new InvalidOperationException(Conflict);
                    port = candidate;
                }
                if (port == 0) throw new InvalidOperationException(Unsupported);
                return port;
            }
        }

        private static int LocalPort(string endpoint)
        {
            var match = Regex.Match(endpoint, @"^(?:http://)?(?:127\.0\.0\.1|localhost):([0-9]{1,5})/?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || !ushort.TryParse(match.Groups[1].Value, out ushort port) || port == 0)
                throw new InvalidOperationException(Unsupported);
            return port;
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetExtendedTcpTable(
            [Out] byte[] table, ref int bytes, bool sort, int family, int tableClass, int reserved);

        internal static Route[] Passive() { return Listeners(ListenerTable(), SystemPort()); }

        internal static byte[] ListenerTable(int tableClass = 3)
        {
            const int Ipv4 = 2, InsufficientBuffer = 122;
            int size = 0;
            byte[] data = null;
            // The listener count may change between the sizing call and the actual read.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int error = GetExtendedTcpTable(data, ref size, false, Ipv4, tableClass, 0);
                if (error == 0 && data != null) return data;
                if (error != InsufficientBuffer || size < 4 || size > 16 * 1024 * 1024)
                    throw new InvalidOperationException("无法读取本机端口的监听状态，请稍后重试。");
                data = new byte[size];
            }
            throw new InvalidOperationException("本机端口正在变化，请稍后重试。");
        }

        private static Route[] Listeners(byte[] table, int system)
        {
            const int RowSize = 24;
            int count = BitConverter.ToInt32(table, 0);
            if (count < 0 || count > (table.Length - 4) / RowSize)
                throw new InvalidOperationException("无法确认代理端口的归属，请稍后重试。");
            var ports = new Dictionary<int,int>();
            for (int i=0; i<count; i++)
            {
                int row = 4 + i * RowSize;
                int port = (table[row+8] << 8) | table[row+9];
                uint address = BitConverter.ToUInt32(table,row+4);
                if (address!=0 && address!=0x0100007F) continue;
                int pid=BitConverter.ToInt32(table,row+20);
                if (ports.TryGetValue(port,out int previous) && previous!=pid) pid=-1;
                ports[port]=pid;
            }
            var routes = new List<Route>();
            int session;
            using(var self = Process.GetCurrentProcess()) session=self.SessionId;
            foreach(var pair in ports)
            {
                if(pair.Value<=0)
                {
                    if(pair.Key==system) throw new InvalidOperationException(Conflict);
                    continue;
                }
                try
                {
                    using (var p = Process.GetProcessById(pair.Value))
                    {
                        if (p.SessionId!=session && p.SessionId!=0) continue;
                        var name=p.ProcessName;
                        if (system==pair.Key || Known(name))
                        {
                            long created;
                            try { created=p.StartTime.ToFileTimeUtc(); }
                            catch (Win32Exception e) when (e.NativeErrorCode==5 && p.SessionId==0)
                            {
                                // A system service may deny query access. Still match owner, PID and port.
                                created=0;
                            }
                            routes.Add(new Route(pair.Key,p.Id,name,system,created));
                        }
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is Win32Exception)
                {
                    if (system==pair.Key) throw new InvalidOperationException("无法确认代理进程身份，请检查代理软件后重试。");
                }
            }
            return routes.ToArray();
        }
    }
}
