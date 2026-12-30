using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace CodexLink
{
    internal static class Installer
    {
        private const string Label = "Codex - 专用代理";
        private static readonly string Home = Path.Combine(Program.Local, "Programs", "CodexLink");

        private static string Digest(string path)
        {
            using (var hash = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
        }

        private static void EnsureDirectory(string path)
        {
            Directory.CreateDirectory(path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("安装目录被重定向。为保护现有文件，已停止安装。");
        }

        private static string Temporary(string directory, string extension)
        {
            return Path.Combine(directory, ".codexlink-" + Guid.NewGuid().ToString("N") + extension);
        }

        private static void Clean(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string InstallCopy(string folder, string digest)
        {
            string target = Path.Combine(folder, "CodexLink.exe");
            if (!File.Exists(target))
            {
                string stage = Temporary(folder, ".tmp");
                try
                {
                    File.Copy(Program.Self, stage, false);
                    if (Digest(stage) != digest) throw new IOException("复制校验失败。");
                    File.Move(stage, target);
                }
                finally { Clean(stage); }
            }
            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0 || Digest(target) != digest)
                throw new InvalidOperationException("现有启动文件与当前版本不一致，已保留原文件并停止安装。");
            return target;
        }

        // Store an icon locally so Store updates do not leave a version-specific shortcut icon.
        [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern uint Extract(string path, int index, int width, int height,
                                            out IntPtr icon, out uint id, uint count, uint flags);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        private static string MakeIcon(string app, string folder, string fallback)
        {
            string file = Path.Combine(folder, "ChatGPT.ico");
            if (File.Exists(file)) return file;
            string temp = Temporary(folder, ".ico");
            try
            {
                var frames = new List<byte[]>();
                var widths = new List<int>();
                foreach (int side in new[] { 16, 24, 32, 48, 64, 128, 256 })
                {
                    IntPtr handle;
                    uint id;
                    if (Extract(app, 0, side, side, out handle, out id, 1, 0) != 1 || handle == IntPtr.Zero) continue;
                    try
                    {
                        using (var icon = Icon.FromHandle(handle))
                        using (var bitmap = icon.ToBitmap())
                        using (var buffer = new MemoryStream())
                        {
                            if (bitmap.Width != bitmap.Height || bitmap.Width > 256 || widths.Contains(bitmap.Width)) continue;
                            bitmap.Save(buffer, ImageFormat.Png);
                            frames.Add(buffer.ToArray());
                            widths.Add(bitmap.Width);
                        }
                    }
                    finally { DestroyIcon(handle); }
                }
                if (frames.Count == 0) return fallback;
                using (var output = new BinaryWriter(new FileStream(temp, FileMode.CreateNew, FileAccess.Write)))
                {
                    output.Write((ushort)0);
                    output.Write((ushort)1);
                    output.Write((ushort)frames.Count);
                    int offset = 6 + 16 * frames.Count;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        byte n = (byte)(widths[i] % 256);
                        output.Write(new byte[] { n, n, 0, 0 });
                        output.Write((ushort)1);
                        output.Write((ushort)32);
                        output.Write(frames[i].Length);
                        output.Write(offset);
                        offset += frames[i].Length;
                    }
                    foreach (var data in frames) output.Write(data);
                }
                File.Move(temp, file);
                return file;
            }
            catch (ExternalException) { return fallback; }
            catch (ArgumentException) { return fallback; }
            catch (IOException) { return fallback; }
            catch (UnauthorizedAccessException) { return fallback; }
            finally { Clean(temp); }
        }

        // Only replace a shortcut if the prior installation recorded its exact bytes.
        private static string ChooseLink(string desktop, string receipt, out string previous)
        {
            previous = null;
            if (File.Exists(receipt) && new FileInfo(receipt).Length < 1024)
            {
                var data = File.ReadAllLines(receipt);
                if ((data.Length == 2 || data.Length == 3) && data[0].StartsWith(Label, StringComparison.Ordinal)
                    && data[0].EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    && data[0].IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                {
                    string owned = Path.Combine(desktop, data[0]);
                    if (File.Exists(owned) && (File.GetAttributes(owned) & FileAttributes.ReparsePoint) == 0
                        && new FileInfo(owned).Length < 1024 * 1024)
                    {
                        string hash = Digest(owned);
                        if (hash == data[1] || (data.Length == 3 && hash == data[2]))
                        {
                            previous = hash;
                            return owned;
                        }
                    }
                }
            }
            for (int i = 0; i < 100; i++)
            {
                string suffix = i == 0 ? "" : i == 1 ? " (CodexLink)" : " (CodexLink " + i + ")";
                string candidate = Path.Combine(desktop, Label + suffix + ".lnk");
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
            throw new InvalidOperationException("同名桌面图标过多。请整理后重试，已有图标未修改。");
        }

        internal static void Install(StoreApp app)
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop))
                throw new InvalidOperationException("无法定位当前用户的桌面，请检查桌面文件夹。");
            EnsureDirectory(Home);
            string digest = Digest(Program.Self);
            string folder = Path.Combine(Home, "v" + typeof(Installer).Assembly.GetName().Version.ToString(3) + "-" + digest.Substring(0, 12));
            EnsureDirectory(folder);
            string target = InstallCopy(folder, digest);
            string icon = MakeIcon(app.Image, folder, target);
            string receipt = Path.Combine(Home, "shortcut-v1.txt");
            string previous;
            string link = ChooseLink(desktop, receipt, out previous);
            string stagedLink = Temporary(desktop, ".lnk");
            string stagedReceipt = Temporary(Home, ".tmp");
            try
            {
                ShellLink.Write(stagedLink, target, icon);
                string linkHash = Digest(stagedLink);
                // Record both possible states before committing the shortcut. If the
                // desktop write is interrupted the previous link remains identifiable.
                File.WriteAllLines(stagedReceipt, new[] { Path.GetFileName(link), linkHash, previous ?? "" }, Encoding.UTF8);
                if (File.Exists(receipt)) File.Replace(stagedReceipt, receipt, null);
                else File.Move(stagedReceipt, receipt);
                if (previous == null) File.Move(stagedLink, link);
                else
                {
                    if (Digest(link) != previous)
                        throw new InvalidOperationException("安装时快捷方式发生了变化，已停止替换。请重新运行。");
                    File.Replace(stagedLink, link, null);
                }
            }
            finally
            {
                Clean(stagedLink);
                Clean(stagedReceipt);
            }
            string verb = previous == null ? "已创建" : "已更新";
            string note = previous == null && Path.GetFileNameWithoutExtension(link) != Label
                ? "\r\n原来的同名图标已保留。" : "";
            MessageBox.Show(verb + "桌面快捷方式\r\n「" + Path.GetFileNameWithoutExtension(link) + "」" + note +
                "\r\n\r\n请保持代理软件运行。若 ChatGPT 已打开，请先从托盘退出，然后双击新图标。" +
                "\r\n\r\n原有网络设置未更改。可以删除下载的安装文件。", Program.Title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    internal static class ShellLink
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class LinkClass { }

        // Preserve the native IShellLinkW vtable order. Unused slots are never invoked.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath();
            void GetIDList();
            void SetIDList();
            void GetDescription();
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory();
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments();
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey();
            void SetHotkey();
            void GetShowCmd();
            void SetShowCmd(int command);
            void GetIconLocation();
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath();
            void Resolve();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        internal static void Write(string file, string target, string icon)
        {
            var shell = (IShellLinkW)new LinkClass();
            try
            {
                shell.SetPath(target);
                shell.SetArguments(Program.LaunchFlag);
                shell.SetWorkingDirectory(Path.GetDirectoryName(target));
                shell.SetIconLocation(icon, 0);
                shell.SetDescription("CodexLink · 通过本机代理打开 ChatGPT / Codex");
                shell.SetShowCmd(1);
                ((IPersistFile)shell).Save(file, true);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }
}
