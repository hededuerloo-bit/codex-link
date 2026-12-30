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

namespace CodexLink
{
    internal static class Proxy
    {
        private const string NoProxy =
            "未找到可用的本机代理。请先启动 Clash Verge 或支持本机 HTTP 系统代理的客户端，再重新打开专用入口。";
        private const string Unsupported =
            "无法确认当前系统代理。专用入口需要由受支持的客户端提供本机 HTTP 或混合代理。请检查代理客户端后重试。";
        private const string Conflict =
            "检测到多个不同的代理入口。请确认当前使用的代理客户端和系统代理设置一致，再重新打开专用入口。";

        // Process names are an additional check on a configured endpoint, never a source of ports.
        private static readonly HashSet<string> VergeCores = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase) { "verge-mihomo", "verge-mihomo-alpha" };
        private static readonly HashSet<string> SystemCores = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            "mihomo", "mihomo-alpha", "clash", "clash-meta", "clash-win64",
            "clash-win64-meta", "sing-box", "xray", "v2ray", "v2rayN", "Hiddify",
            "nekobox_core", "nekoray_core", "privoxy"
        };

        internal static string Discover()
        {
            try
            {
                int system = SystemPort();
                int verge = system == 0 || VergeRunning() ? VergePort() : 0;
                if (system == 0 && verge == 0)
                    throw new InvalidOperationException(NoProxy);

                byte[] table = ListenerTable();
                if (system != 0)
                {
                    string owner = ListenerOwner(table, system);
                    if (owner == null)
                        throw new InvalidOperationException(NoProxy);
                    if (!SystemCores.Contains(owner) && !VergeCores.Contains(owner))
                        throw new InvalidOperationException(Unsupported);

                    // A leftover config from an inactive Verge install is not a competing proxy.
                    if (verge != 0 && system != verge &&
                        (VergeCores.Contains(owner) || VergeCores.Contains(ListenerOwner(table, verge))))
                        throw new InvalidOperationException(Conflict);
                    return Endpoint(system);
                }

                if (!VergeCores.Contains(ListenerOwner(table, verge)))
                    throw new InvalidOperationException(NoProxy);
                return Endpoint(verge);
            }
            catch (Exception ex) when (ex is IOException || ex is SecurityException ||
                                       ex is UnauthorizedAccessException || ex is Win32Exception)
            {
                throw new InvalidOperationException("无法读取本机代理状态。请检查代理客户端是否正常运行，再重试。", ex);
            }
        }

        private static string Endpoint(int port)
        {
            return "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        }

        // Ignore a stale Verge profile if a different system proxy is in use.
        private static bool VergeRunning()
        {
            foreach (string name in VergeCores)
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes) process.Dispose();
                if (processes.Length != 0) return true;
            }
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

        private static byte[] ListenerTable()
        {
            const int Ipv4 = 2, OwnerPidListener = 3, InsufficientBuffer = 122;
            int size = 0;
            byte[] data = null;
            // The listener count may change between the sizing call and the actual read.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int error = GetExtendedTcpTable(data, ref size, false, Ipv4, OwnerPidListener, 0);
                if (error == 0 && data != null) return data;
                if (error != InsufficientBuffer || size < 4 || size > 16 * 1024 * 1024)
                    throw new InvalidOperationException("无法读取本机端口的监听状态，请稍后重试。");
                data = new byte[size];
            }
            throw new InvalidOperationException("本机端口正在变化，请稍后重试。");
        }

        private static string ListenerOwner(byte[] table, int port)
        {
            // MIB_TCPTABLE_OWNER_PID = DWORD count + rows of six DWORDs. Port is in network order.
            const int RowSize = 24;
            int count = BitConverter.ToInt32(table, 0);
            if (count < 0 || count > (table.Length - 4) / RowSize)
                throw new InvalidOperationException("无法确认代理端口的归属，请稍后重试。");
            int pid = 0;
            for (int i = 0; i < count; i++)
            {
                int row = 4 + i * RowSize;
                if ((table[row + 8] << 8 | table[row + 9]) != port) continue;
                uint address = BitConverter.ToUInt32(table, row + 4);
                if (address != 0 && address != 0x0100007F) continue;
                if (pid != 0) throw new InvalidOperationException(Conflict);
                pid = BitConverter.ToInt32(table, row + 20);
                if (pid <= 0) throw new InvalidOperationException(Unsupported);
            }
            if (pid == 0) return null;
            try
            {
                using (var process = Process.GetProcessById(pid)) return process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                throw new InvalidOperationException("代理进程已退出或正在重启，请稍后重试。", ex);
            }
        }
    }
}
