using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("CodexLink")]
[assembly: AssemblyDescription("Codex 专用代理启动器")]
[assembly: AssemblyProduct("CodexLink")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace CodexLink
{
    internal static class Program
    {
        internal const string Title = "CodexLink · 专用代理";
        internal const string LaunchFlag = "--launch";
        internal static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        internal static readonly string Self = Assembly.GetExecutingAssembly().Location;

        [STAThread]
        private static int Main(string[] args)
        {
            bool launch = args.Length == 1 && args[0] == LaunchFlag;
            try
            {
                if (!Environment.Is64BitOperatingSystem || !Path.IsPathRooted(Local))
                    throw new InvalidOperationException("请在 Windows 11 64 位系统的普通用户账户下运行。");
                if (args.Length != 0 && !launch)
                    throw new InvalidOperationException("请直接双击安装文件，或使用桌面上的专用代理图标。");

                // Serialize shortcuts opened simultaneously in this sign-in session.
                bool owner;
                using (var gate = new Mutex(true, @"Local\CodexLink.8dd424af-f178-4cc3-ab6e-fbf084d4d2d5", out owner))
                {
                    if (!owner) return 0;
                    try
                    {
                        var app = StoreApp.Find();
                        if (launch) app.Launch();
                        else Installer.Install(app);
                    }
                    finally { gate.ReleaseMutex(); }
                }
                return 0;
            }
            catch (InvalidOperationException e)
            {
                Warn(e.Message);
            }
            catch (Exception e)
            {
                // Never expose config lines, environment values or user-specific paths.
                string hint = launch
                    ? "无法启动。请检查代理软件是否运行，并确认商店版 ChatGPT 已安装且可以从原入口打开。"
                    : "未能完成安装。请确认本地应用目录和桌面允许写入，再重新打开安装文件。";
                Warn(hint + "\r\n\r\n错误代码 0x" + e.HResult.ToString("X8"));
            }
            return 1;
        }

        private static void Warn(string message)
        {
            MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal sealed class StoreApp
    {
        private const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        private const int More = 122;
        private const string Missing = "未找到受支持的 ChatGPT / Codex 桌面应用。\r\n请先安装或更新 Microsoft Store 版应用，再重试。";
        private readonly string alias;
        internal readonly string Image;

        private StoreApp(string entry, string image) { alias = entry; Image = image; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names,
                                                             ref uint length, IntPtr buffer);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder family);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        private static IEnumerable<string> PackageRoots()
        {
            uint count = 0, chars = 0;
            int code = GetPackagesByPackageFamily(Family, ref count, IntPtr.Zero, ref chars, IntPtr.Zero);
            if (code != More || count == 0 || count > 128 || chars == 0 || chars > 65536)
                yield break;
            IntPtr table = IntPtr.Zero, data = IntPtr.Zero;
            try
            {
                table = Marshal.AllocHGlobal(checked((int)count * IntPtr.Size));
                data = Marshal.AllocHGlobal(checked((int)chars * 2));
                if (GetPackagesByPackageFamily(Family, ref count, table, ref chars, data) != 0)
                    yield break;
                for (int i = 0; i < count; ++i)
                {
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(table, i * IntPtr.Size));
                    uint size = 0;
                    if (GetPackagePathByFullName(name, ref size, null) != More || size < 2 || size > 32768)
                        continue;
                    var path = new StringBuilder((int)size);
                    if (GetPackagePathByFullName(name, ref size, path) == 0)
                        yield return path.ToString();
                }
            }
            finally
            {
                Marshal.FreeHGlobal(data);
                Marshal.FreeHGlobal(table);
            }
        }

        internal static StoreApp Find()
        {
            // Only the registered alias starts the app. The versioned executable supplies the icon.
            string directory = Path.Combine(Program.Local, @"Microsoft\WindowsApps", Family);
            foreach (string root in PackageRoots())
            {
                string image = Path.Combine(root, "app", "ChatGPT.exe");
                if (!File.Exists(image)) continue;
                string entry = Path.Combine(directory, "chatgpt-desktop.exe");
                if (!File.Exists(entry) || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) == 0)
                    throw new InvalidOperationException("未找到商店版桌面启动入口。\r\n请在 Windows 设置的“应用执行别名”中检查 ChatGPT / Codex，或更新商店应用。");
                return new StoreApp(entry, image);
            }
            throw new InvalidOperationException(Missing);
        }

        private static bool Running()
        {
            int session = Process.GetCurrentProcess().SessionId;
            foreach (var name in new[] { "ChatGPT", "Codex" })
            {
                foreach (Process process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        if (process.SessionId != session) continue;
                        IntPtr handle = OpenProcess(0x1000, false, process.Id); // QUERY_LIMITED_INFORMATION
                        if (handle == IntPtr.Zero)
                        {
                            if (Marshal.GetLastWin32Error() == 5 && name == "ChatGPT") return true;
                            continue;
                        }
                        try
                        {
                            uint len = 256;
                            var id = new StringBuilder((int)len);
                            if (GetPackageFamilyName(handle, ref len, id) == 0 &&
                                Family.Equals(id.ToString(), StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                        finally { CloseHandle(handle); }
                    }
                    catch (InvalidOperationException) { /* Process already exited. */ }
                    catch (Win32Exception) { if (name == "ChatGPT") return true; }
                }
            }
            return false;
        }

        private static string Bypass(string existing)
        {
            var values = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in ("localhost,127.0.0.1,::1," + existing).Split(','))
            {
                var item = part.Trim();
                if (item.Length > 0 && seen.Add(item)) values.Add(item);
            }
            return string.Join(",", values);
        }

        internal void Launch()
        {
            if (Running())
                throw new InvalidOperationException("ChatGPT / Codex 已在运行。\r\n\r\n请保存工作，从任务栏托盘完全退出应用，再双击专用代理图标。当前会话未被关闭。");
            string endpoint = Proxy.Discover();
            var info = new ProcessStartInfo
            {
                FileName = alias,
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            var env = info.EnvironmentVariables;
            env["HTTP_PROXY"] = env["HTTPS_PROXY"] = env["ALL_PROXY"] = endpoint;
            env["NO_PROXY"] = Bypass(env["NO_PROXY"]);
            using (var child = Process.Start(info))
            {
                if (child == null) throw new InvalidOperationException("Windows 未能启动桌面应用。请检查应用执行别名。");
            }
        }
    }
}
