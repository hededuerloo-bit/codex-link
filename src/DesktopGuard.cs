using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexLink
{
    internal sealed class DesktopInstance
    {
        internal readonly int Pid;
        internal readonly long Created;
        internal readonly bool Visible;

        internal DesktopInstance(int pid, long created, bool visible)
        {
            Pid = pid;
            Created = created;
            Visible = visible;
        }

        internal bool SameAs(DesktopInstance other)
        {
            return Pid == other.Pid && Created == other.Created;
        }
    }

    internal interface IDesktop
    {
        DesktopInstance[] Snapshot();
        void EndConfirmed(DesktopInstance[] targets);
    }

    internal sealed class SnapshotException : InvalidOperationException
    {
        internal SnapshotException(string stage, int pid = 0, int error = 0)
            : base("暂时无法确认 ChatGPT 的状态，已停止操作。请稍后重试。\r\n\r\n" +
                   "检查项：" + stage + (pid > 0 ? " · PID " + pid : "") +
                   (error != 0 ? " · 错误码 " + error : "")) { }
    }

    internal static class DesktopGuard
    {
        internal const string OpenWindow =
            "ChatGPT 仍有打开或最小化的窗口。\r\n请先保存工作，从应用菜单或托盘退出后再打开专用入口。";
        internal const string Changed =
            "等待期间出现了新的 ChatGPT 进程。为避免关闭新会话，已停止操作。请检查应用后重试。";

        private static DesktopInstance[] Background(IDesktop desktop, DesktopInstance[] allowed)
        {
            var current = desktop.Snapshot();
            if (current.Any(p => p.Visible)) throw new InvalidOperationException(OpenWindow);
            if (allowed != null && current.Any(p => !allowed.Any(p.SameAs)))
                throw new InvalidOperationException(Changed);
            return current;
        }

        // Read-only retry. Never repeat a confirmation or termination.
        private static DesktopInstance[] Observe(IDesktop desktop, DesktopInstance[] allowed,
                                                 Action<int> pause, ref int retries)
        {
            while (true)
            {
                try { return Background(desktop, allowed); }
                catch (SnapshotException) when (retries > 0)
                {
                    retries--;
                    pause(500);
                }
            }
        }

        internal static void RequireEmpty(IDesktop desktop, Action<int> pause, ref int retries)
        {
            Observe(desktop, new DesktopInstance[0], pause, ref retries);
        }

        // Only the explicitly approved, still-present subset may be stopped.
        internal static void StopEach(IDesktop desktop, DesktopInstance[] approved, Action<DesktopInstance> stop)
        {
            foreach (var target in approved)
            {
                if (Background(desktop, approved).Any(target.SameAs)) stop(target);
            }
        }

        internal static bool Prepare(IDesktop desktop, Func<int[], bool> confirm,
                                     Action checkProxy, Action<int> pause, Func<bool> preflight)
        {
            int retries = 10; // One shared budget for the entire read-only phase.
            var initial = Observe(desktop, null, pause, ref retries);
            if (!preflight()) return false;
            if (initial.Length == 0) return true;
            var remaining = Observe(desktop, initial, pause, ref retries);
            if (remaining.Length == 0) return true;
            for (int i = 0; i < 10; i++)
            {
                pause(500);
                remaining = Observe(desktop, initial, pause, ref retries);
                if (remaining.Length == 0) return true;
            }
            if (!confirm(remaining.Select(p => p.Pid).ToArray())) return false;

            checkProxy();
            var approved = remaining;
            SnapshotException interrupted = null;
            // Windows may deny image queries briefly while the process is exiting.
            // If a batch is interrupted, observe only. Never resume killing on a retry.
            try
            {
                approved = Background(desktop, remaining);
                if (approved.Length == 0) return true;
                desktop.EndConfirmed(approved);
            }
            catch (SnapshotException ex) { interrupted = ex; }
            for (int i = 0; i <= 20; i++)
            {
                try
                {
                    if (Background(desktop, approved).Length == 0) return true;
                }
                catch (SnapshotException) when (i < 20) { }
                if (i == 20) break;
                pause(200);
            }
            if (interrupted != null) throw interrupted;
            throw new InvalidOperationException("ChatGPT 尚未完全退出，未重复启动。请稍后再试。");
        }
    }

    // One WindowsDesktop per launch. Retain identities even if a later read fails.
    internal sealed class CandidateSet
    {
        private readonly long started;
        private HashSet<int> first;
        private readonly Dictionary<int, long> seen = new Dictionary<int, long>();

        internal CandidateSet(long started) { this.started = started; }

        internal void Begin(IEnumerable<int> pids)
        {
            if (first == null) first = new HashSet<int>(pids);
        }

        internal void Check(DesktopInstance item)
        {
            long created;
            if (!first.Contains(item.Pid) || item.Created > started ||
                (seen.TryGetValue(item.Pid, out created) && created != item.Created))
                throw new InvalidOperationException(DesktopGuard.Changed);
            seen[item.Pid] = item.Created;
        }
    }

    internal sealed class WindowsDesktop : IDesktop
    {
        private const uint Query = 0x1000, Synchronize = 0x100000, Terminate = 1;
        private const int NoPackage = 15700;
        private readonly string image;
        private readonly int session;
        private readonly SecurityIdentifier user;
        private readonly CandidateSet candidatesAtStart = new CandidateSet(DateTime.UtcNow.ToFileTimeUtc());

        internal WindowsDesktop(string image)
        {
            this.image = image;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            using (var identity = WindowsIdentity.GetCurrent()) user = identity.User;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackageFamilyName(SafeProcessHandle process, ref uint length, StringBuilder family);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
                                                              StringBuilder path, ref uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
                                                    out long exited, out long kernel, out long cpu);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ProcessIdToSessionId(int pid, out int id);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);
        private delegate bool WindowCallback(IntPtr hwnd, IntPtr arg);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr arg);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        private static HashSet<int> VisibleWindows()
        {
            var found = new HashSet<int>();
            if (!EnumWindows((hwnd, arg) =>
            {
                int pid;
                if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out pid) != 0)
                    found.Add(pid);
                return true;
            }, IntPtr.Zero))
                throw new SnapshotException("枚举窗口");
            return found;
        }

        private static bool Exited(SafeProcessHandle handle, uint milliseconds = 0)
        {
            uint result = WaitForSingleObject(handle, milliseconds);
            if (result == 0) return true;
            if (result == 258) return false;
            throw new SnapshotException("检查退出状态", 0, Marshal.GetLastWin32Error());
        }

        private static SafeProcessHandle Open(int pid, bool forExit)
        {
            var handle = OpenProcess(Query | Synchronize | (forExit ? Terminate : 0), false, pid);
            if (!handle.IsInvalid) return handle;
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error == 87) return null; // Gone between enumeration and OpenProcess.
            if (forExit) throw new InvalidOperationException(
                "无法取得已确认进程的退出权限，未执行强制清理。请正常退出后再试。");
            throw new SnapshotException("打开进程", pid, error);
        }

        private DesktopInstance Identify(SafeProcessHandle handle, int pid, bool visible)
        {
            if (Exited(handle)) return null;
            try
            {
                int ownerSession;
                if (!ProcessIdToSessionId(pid, out ownerSession))
                    throw new SnapshotException("检查会话", pid, Marshal.GetLastWin32Error());
                if (ownerSession != session) return null;
                uint size = 256;
                var family = new StringBuilder((int)size);
                int status = GetPackageFamilyName(handle, ref size, family);
                if (status == NoPackage) return null;
                if (status != 0) throw new SnapshotException("读取应用包", pid, status);
                if (!StoreApp.Family.Equals(family.ToString(), StringComparison.OrdinalIgnoreCase)) return null;

                size = 32768;
                var path = new StringBuilder((int)size);
                if (!QueryFullProcessImageNameW(handle, 0, path, ref size))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 5 && Exited(handle, 300)) return null;
                    throw new SnapshotException("读取应用路径", pid, error);
                }
                if (!image.Equals(path.ToString(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("ChatGPT 进程与当前安装路径不一致，已停止操作。请确认应用已退出并完成更新。");
                SafeAccessTokenHandle token;
                if (!OpenProcessToken(handle, 8, out token))
                    throw new SnapshotException("读取进程用户", pid, Marshal.GetLastWin32Error());
                using (token)
                using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                {
                    if (user == null || owner.User == null) throw new SnapshotException("核对进程用户", pid);
                    if (!user.Equals(owner.User)) return null;
                }
                long created, exited, kernel, cpu;
                if (!GetProcessTimes(handle, out created, out exited, out kernel, out cpu))
                    throw new SnapshotException("读取创建时间", pid, Marshal.GetLastWin32Error());
                return new DesktopInstance(pid, created, visible);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Security.SecurityException ||
                                       ex is ArgumentException || ex is System.ComponentModel.Win32Exception)
            {
                if (Exited(handle)) return null;
                if (ex is InvalidOperationException) throw;
                throw new SnapshotException("核对进程用户", pid, ex.HResult);
            }
        }

        public DesktopInstance[] Snapshot()
        {
            var matches = new List<DesktopInstance>();
            Process[] candidates;
            try { candidates = Process.GetProcessesByName("ChatGPT"); }
            catch (System.ComponentModel.Win32Exception e)
            {
                throw new SnapshotException("枚举进程", 0, e.NativeErrorCode);
            }
            try
            {
                candidatesAtStart.Begin(candidates.Select(p => p.Id));
                var visible = VisibleWindows();
                foreach (var candidate in candidates)
                {
                    int pid = candidate.Id;
                    int scope;
                    if (ProcessIdToSessionId(pid, out scope) && scope != session) continue;
                    using (var handle = Open(pid, false))
                    {
                        if (handle == null) continue;
                        var item = Identify(handle, pid, visible.Contains(pid));
                        if (item == null) continue;
                        candidatesAtStart.Check(item);
                        matches.Add(item);
                    }
                }
            }
            finally { foreach (var p in candidates) p.Dispose(); }
            return matches.OrderBy(p => p.Created).ToArray();
        }

        public void EndConfirmed(DesktopInstance[] targets)
        {
            // Preflight all handles first. Never act on a PID alone or walk a process tree.
            var handles = new Dictionary<int, SafeProcessHandle>();
            try
            {
                foreach (var target in targets)
                {
                    var handle = Open(target.Pid, true);
                    if (handle == null) continue;
                    handles.Add(target.Pid, handle);
                    var actual = Identify(handle, target.Pid, false);
                    if (actual == null && Exited(handle)) continue;
                    if (actual == null || !target.SameAs(actual))
                        throw new InvalidOperationException(DesktopGuard.Changed);
                }
                DesktopGuard.StopEach(this, targets, target =>
                {
                    SafeProcessHandle handle;
                    if (!handles.TryGetValue(target.Pid, out handle)) throw new InvalidOperationException(DesktopGuard.Changed);
                    if (Exited(handle)) return;
                    var windows = VisibleWindows();
                    if (targets.Any(p => windows.Contains(p.Pid)))
                        throw new InvalidOperationException("检测到窗口重新出现，已停止后续清理。");
                    if (!TerminateProcess(handle, 1) && !Exited(handle, 200))
                        throw new InvalidOperationException("部分后台进程未能退出，已停止后续清理。请检查后再试。");
                    if (!Exited(handle, 1000))
                        throw new SnapshotException("等待进程退出", target.Pid);
                });
            }
            finally { foreach (var handle in handles.Values) handle.Dispose(); }
        }
    }
}
