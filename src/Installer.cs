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
        private const string Label = "Codex - 专用代理 1.5";
        private const string PreviousLabel = "Codex - 专用代理 1.4";
        private const string ClassicLabel = "Codex - 专用代理";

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

        private static string LinkName(string label, int index)
        {
            string suffix = index == 0 ? "" : index == 1 ? " (CodexLink)" : " (CodexLink " + index + ")";
            return label + suffix + ".lnk";
        }

        // Accept only exact names generated by the matching installer and unchanged bytes.
        private static string OwnedLink(string desktop, string receipt, string label, out string previous)
        {
            previous = null;
            if (!File.Exists(receipt) || new FileInfo(receipt).Length >= 1024 ||
                (File.GetAttributes(receipt) & FileAttributes.ReparsePoint) != 0) return null;
            var data = File.ReadAllLines(receipt);
            if (data.Length != 2 && data.Length != 3) return null;
            for (int i = 0; i < 100; i++)
            {
                if (data[0] != LinkName(label, i)) continue;
                string owned = Path.Combine(desktop, data[0]);
                if (!File.Exists(owned) || (File.GetAttributes(owned) & FileAttributes.ReparsePoint) != 0
                    || new FileInfo(owned).Length >= 1024 * 1024) return null;
                string hash = Digest(owned);
                if (hash != data[1] && (data.Length != 3 || hash != data[2])) return null;
                previous = hash;
                return owned;
            }
            return null;
        }

        private static string ChooseLink(string desktop, string receipt, out string previous)
        {
            string existing = OwnedLink(desktop, receipt, Label, out previous);
            if (existing != null) return existing;
            for (int i = 0; i < 100; i++)
            {
                string candidate = Path.Combine(desktop, LinkName(Label, i));
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
            throw new InvalidOperationException("同名桌面图标过多。请整理后重试，已有图标未修改。");
        }

        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int change, uint flags, string path, IntPtr other);

        private static void NotifyDesktop(string desktop, string link, bool replaced, string removed)
        {
            const int Create = 0x2, Delete = 0x4, UpdateDir = 0x1000, UpdateItem = 0x2000;
            const uint PathW = 0x5, Flush = 0x1000;
            SHChangeNotify(replaced ? UpdateItem : Create, PathW, link, IntPtr.Zero);
            if (removed != null) SHChangeNotify(Delete, PathW, removed, IntPtr.Zero);
            SHChangeNotify(UpdateDir, PathW | Flush, desktop, IntPtr.Zero);
        }

        internal static void Install()
        {
            string message;
            bool owner;
            // Serialize with the 1.4 dashboard, which can still write the legacy shortcut.
            using (var gate = new System.Threading.Mutex(true, @"Local\CodexLink.Install14", out owner))
            {
                if (!owner) throw new InvalidOperationException("另一个快捷方式安装正在进行，请稍后再试。");
                try
                {
                    string home = Path.Combine(@"D:\Codex\CodexLink\V1.5",
                        System.Security.Principal.WindowsIdentity.GetCurrent().User.Value, "launcher");
                    message = InstallCore(StoreApp.Find().Image,
                        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), home,
                        Path.Combine(Journal.Home, "launcher", "shortcut-v14.txt"),
                        Path.Combine(Program.Local, "Programs", "CodexLink", "shortcut-v1.txt"));
                    // The virtual desktop also merges items from the public desktop.
                    StoreApp.RefreshDesktop();
                }
                finally { gate.ReleaseMutex(); }
            }
            MessageBox.Show(message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        internal static string InstallCore(string image, string desktop, string home,
                                           string previousReceipt, string classicReceipt)
        {
            if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop))
                throw new InvalidOperationException("无法定位当前用户的桌面，请检查桌面文件夹。");
            EnsureDirectory(home);
            string digest = Digest(Program.Self);
            string folder = Path.Combine(home, "v" + typeof(Installer).Assembly.GetName().Version.ToString(3) + "-" + digest.Substring(0, 12));
            EnsureDirectory(folder);
            string target = InstallCopy(folder, digest);
            string icon = MakeIcon(image, folder, target);
            string receipt = Path.Combine(home, "shortcut-v15.txt");
            string previous;
            string link = ChooseLink(desktop, receipt, out previous);
            string stagedLink = Temporary(desktop, ".lnk");
            string stagedReceipt = Temporary(home, ".tmp");
            try
            {
                ShellLink.Write(stagedLink, target, icon);
                ShellLink.Verify(stagedLink, target);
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
                if (Digest(link) != linkHash || Digest(target) != digest)
                    throw new IOException("安装后校验失败。");
            }
            finally
            {
                Clean(stagedLink);
                Clean(stagedReceipt);
            }
            // Migrate one owned shortcut only after the new one is usable. Keep other parallel versions.
            string note = "";
            string removed = null;
            try
            {
                string oldHash;
                string old = File.Exists(previousReceipt)
                    ? OwnedLink(desktop, previousReceipt, PreviousLabel, out oldHash)
                    : OwnedLink(desktop, classicReceipt, ClassicLabel, out oldHash);
                if (old != null)
                {
                    string backup = Path.Combine(home, "previous-" + Guid.NewGuid().ToString("N") + ".lnk");
                    if (Digest(old) != oldHash) throw new IOException();
                    File.Move(old, backup);
                    if (Digest(backup) != oldHash)
                    {
                        if (!File.Exists(old)) File.Move(backup, old);
                        throw new IOException();
                    }
                    removed = old;
                }
            }
            catch (IOException) { note = "\r\n旧图标未能完成迁移，请使用新版图标。"; }
            catch (UnauthorizedAccessException) { note = "\r\n无法移动旧图标，请使用新版图标。"; }
            NotifyDesktop(desktop, link, previous != null, removed);
            return "桌面快捷方式已就绪\r\n「" + Path.GetFileNameWithoutExtension(link) + "」" + note +
                "\r\n\r\n下载的安装文件可以删除。启动代理后，双击桌面图标打开 Codex。" +
                "\r\n按住 Shift 打开图标可进入连接助手。";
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
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr data, uint flags);
            void GetIDList();
            void SetIDList();
            void GetDescription();
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory();
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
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

        internal static void Verify(string file, string target)
        {
            var shell = (IShellLinkW)new LinkClass();
            try
            {
                ((IPersistFile)shell).Load(file, 0);
                var path = new StringBuilder(1024);
                var args = new StringBuilder(256);
                shell.GetPath(path, path.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH, no resolution.
                shell.GetArguments(args, args.Capacity);
                if (!target.Equals(path.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    args.ToString() != Program.LaunchFlag)
                    throw new IOException("快捷方式目标或启动参数不正确。");
            }
            finally { Marshal.FinalReleaseComObject(shell); }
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
                shell.SetDescription("CodexLink 1.5 · 启动 Codex，按住 Shift 打开连接助手");
                shell.SetShowCmd(1);
                ((IPersistFile)shell).Save(file, true);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }
}

