using System;
using System.Collections.Generic;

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
[assembly: AssemblyVersion("1.5.1.0")]
[assembly: AssemblyFileVersion("1.5.1.0")]
[assembly: AssemblyInformationalVersion("1.5.1")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace CodexLink
{
    internal static class Program
    {
        internal const string Title = "CodexLink 1.5.1 · 专用代理";
        internal const string LaunchFlag = "--launch";
        internal static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        internal static readonly string Self = Assembly.GetExecutingAssembly().Location;

        internal enum Entry { Install, Launch, Panel, Diagnose }

        internal static Entry SelectEntry(string[] args, bool shift)
        {
            if (args.Length == 0) return shift ? Entry.Panel : Entry.Install;
            if (args.Length == 1)
            {
                if (args[0] == LaunchFlag) return shift ? Entry.Panel : Entry.Launch;
                if (args[0] == "--panel") return Entry.Panel;
                if (args[0] == "--diagnose") return Entry.Diagnose;
            }
            throw new InvalidOperationException("请双击安装文件或桌面上的专用代理图标。");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Entry entry = Entry.Install;
            try
            {
                entry = SelectEntry(args, (Control.ModifierKeys & Keys.Shift) != 0);
                if (!Environment.Is64BitOperatingSystem || !Path.IsPathRooted(Local))
                    throw new InvalidOperationException("请在 Windows 11 64 位系统的普通用户账户下运行。");

                Application.EnableVisualStyles();
                if (entry == Entry.Install)
                {
                    Installer.Install();
                    return 0;
                }
                if (entry != Entry.Launch)
                {
                    using (var window = new Dashboard(entry == Entry.Diagnose))
                    {
                        window.ShowDialog();
                        if (!window.LaunchRequested) return 0;
                        entry = Entry.Launch;
                    }
                }
                // Same launch mutex as 1.3, never held by a passive dashboard.
                bool owner;
                using (var gate = new Mutex(true, @"Local\CodexLink.8dd424af-f178-4cc3-ab6e-fbf084d4d2d5", out owner))
                {
                    if (!owner) { Warn("另一个启动流程仍在进行，请稍后再试。"); return 1; }
                    try { StoreApp.Find().Launch(); }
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
                string hint = entry == Entry.Install
                    ? "未能更新快捷方式。请检查 D 盘和桌面是否可写，再重新运行安装文件。"
                    : entry == Entry.Launch
                    ? "无法启动。请检查代理软件是否运行，并确认商店版 ChatGPT 已安装且可以从原入口打开。"
                    : "无法打开控制台。请确认运行环境可用，再重新打开安装文件。";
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
        internal const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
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

        internal static ProcessStartInfo Proxied(string file, string endpoint)
        {
            var info = new ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            var env = info.EnvironmentVariables;
            env["HTTP_PROXY"] = env["HTTPS_PROXY"] = env["ALL_PROXY"] = endpoint;
            env["NO_PROXY"] = Bypass(env["NO_PROXY"]);
            return info;
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHGetSpecialFolderLocation(IntPtr owner, int folder, out IntPtr pidl);
        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void SHChangeNotify(int change, uint flags, IntPtr item, IntPtr other);

        internal static void RefreshDesktop()
        {
            const int Desktop = 0, UpdatedDirectory = 0x1000;
            const uint IdList = 0, FlushNoWait = 0x2000;
            IntPtr pidl;
            if (SHGetSpecialFolderLocation(IntPtr.Zero, Desktop, out pidl) != 0 || pidl == IntPtr.Zero)
                return;
            try { SHChangeNotify(UpdatedDirectory, IdList | FlushNoWait, pidl, IntPtr.Zero); }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }

        internal void Launch()
        {
            NetworkStatus result = NetworkStatus.Unavailable;
            string endpoint = null;
            Proxy.Route selected = null;
            var desktop = new WindowsDesktop(Image);
            RefreshDesktop();
            Action validate = () =>
            {
                selected.Validate();
                if (!string.Equals(Find().Image, Image, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("代理端口或桌面应用版本已变化，请重新打开专用入口。");
            };
            Func<bool> preflight = () =>
            {
                TimeSpan elapsed = TimeSpan.Zero;
                endpoint = NetworkProbe.Choose(
                    () => { selected = Proxy.Discover(); return selected?.Url; },
                    proxy => result = ProbeNotice.Inspect(selected.Label, () => NetworkProbe.Check(Image, proxy), out elapsed),
                    status => NetworkDialog.Ask(status, elapsed));
                if (endpoint == null) return false;
                validate();
                return true;
            };
            if (!DesktopGuard.Prepare(desktop, ConfirmDialog.Ask, validate, Thread.Sleep, preflight)) return;
            int finalRetries = 8;
            DesktopGuard.RequireEmpty(desktop, Thread.Sleep, ref finalRetries);
            var baseline = Snapshot.Before(Image);
            validate();
            int beforeCheck = finalRetries;
            DesktopGuard.RequireEmpty(desktop, Thread.Sleep, ref finalRetries);
            if (beforeCheck != finalRetries) validate();
            using (var child = Process.Start(Proxied(alias, endpoint)))
            {
                if (child == null) throw new InvalidOperationException("Windows 未能启动桌面应用。请检查应用执行别名。");
            }
            Snapshot.Observe(Image, selected, baseline, result);
        }
    }
}


