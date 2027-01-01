using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexLink
{
    internal enum NetworkStatus { Unavailable, Ready, Forbidden, Unauthorized, Timeout, Failed }

    internal static class NetworkProbe
    {
        private const int MaxReport = 512 * 1024;
        private const int TimeoutMs = 10000;
        private const string Id = "network.websocket_reachability";

        [DataContract]
        private sealed class Report
        {
            [DataMember(Name = "schemaVersion")] public int Schema { get; set; }
            [DataMember(Name = "checks")] public Checks Checks { get; set; }
        }

        [DataContract]
        private sealed class Checks
        {
            [DataMember(Name = Id)] public SocketCheck Socket { get; set; }
        }

        [DataContract]
        private sealed class SocketCheck
        {
            [DataMember(Name = "id")] public string CheckId { get; set; }
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "summary")] public string Summary { get; set; }
            [DataMember(Name = "details")] public Details Details { get; set; }
            [DataMember(Name = "notes")] public string[] Notes { get; set; }
        }

        [DataContract]
        private sealed class Details
        {
            [DataMember(Name = "handshake result")] public string Result { get; set; }
            [DataMember(Name = "handshake transport error")] public string Transport { get; set; }
            [DataMember(Name = "handshake API error")] public string Api { get; set; }
            [DataMember(Name = "immediate close code")] public string Close { get; set; }
            [DataMember(Name = "supports websockets")] public string Supported { get; set; }
        }

        // Match only the protocol status at the start of a dedicated handshake field.
        private static string Code(string field)
        {
            if (string.IsNullOrEmpty(field)) return "";
            return Regex.Match(field, @"^\s*(?:http(?:/\d(?:\.\d)?)?\s+)?(\d{3})(?=\s|:|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;
        }

        internal static NetworkStatus Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxReport) return NetworkStatus.Unavailable;
            Report report;
            try
            {
                using (var input = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    report = (Report)new DataContractJsonSerializer(typeof(Report)).ReadObject(input);
            }
            catch (SerializationException) { return NetworkStatus.Unavailable; }
            catch (System.Xml.XmlException) { return NetworkStatus.Unavailable; }
            var ws = report?.Checks?.Socket;
            if (ws == null || report.Schema != 1 || ws.CheckId != Id) return NetworkStatus.Unavailable;
            var fields = ws.Details;
            if (fields?.Supported == "false") return NetworkStatus.Unavailable;

            foreach (var field in new[] { fields?.Transport, fields?.Api, fields?.Result })
            {
                switch (Code(field))
                {
                    case "403": return NetworkStatus.Forbidden;
                    case "401": return NetworkStatus.Unauthorized;
                }
            }
            if (fields?.Transport == "timeout" ||
                (ws.Summary ?? "").IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                Array.IndexOf(ws.Notes ?? new string[0], "handshake timed out") >= 0)
                return NetworkStatus.Timeout;
            if (ws.Status == "ok" && Code(fields?.Result) == "101" && fields.Close == null &&
                fields.Transport == null && fields.Api == null)
                return NetworkStatus.Ready;
            return NetworkStatus.Failed;
        }

        internal static string Choose(Func<string> discover, Func<string, NetworkStatus> inspect,
                                      Func<NetworkStatus, DialogResult> ask)
        {
            while (true)
            {
                string endpoint = discover();
                if (endpoint == null) return null;
                var status = inspect(endpoint);
                if (status == NetworkStatus.Ready || status == NetworkStatus.Unavailable) return endpoint;
                switch (ask(status))
                {
                    case DialogResult.Retry: continue;
                    case DialogResult.Ignore: return endpoint;
                    default: return null;
                }
            }
        }

        // Keep both pipes flowing without persisting or displaying the diagnostic report.
        private static string Drain(StreamReader reader, int limit)
        {
            char[] buffer = new char[4096];
            var data = new StringBuilder();
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (data.Length < limit) data.Append(buffer, 0, Math.Min(read, limit - data.Length));
            }
            return data.ToString();
        }

        internal static NetworkStatus Check(string image, string endpoint)
        {
            // Resolve only the CLI shipped with this Store application. Never search PATH.
            string cli = Path.Combine(Path.GetDirectoryName(image), "resources", "codex.exe");
            if (!File.Exists(cli)) return NetworkStatus.Unavailable;
            var info = StoreApp.Proxied(cli, endpoint);
            info.Arguments = "doctor --network-only --json";
            return Run(info, TimeoutMs);
        }

        internal static NetworkStatus Run(ProcessStartInfo info, int timeout)
        {
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
            using (var child = new Process { StartInfo = info })
            {
                try
                {
                    if (!child.Start()) return NetworkStatus.Unavailable;
                }
                catch (Win32Exception) { return NetworkStatus.Unavailable; }
                var budget = Stopwatch.StartNew();
                var output = child.StandardOutput;
                var errors = child.StandardError;
                var stdout = Task.Run(() => Drain(output, MaxReport + 1));
                var stderr = Task.Run(() => Drain(errors, 0));
                if (!child.WaitForExit(Math.Max(0, timeout - (int)budget.ElapsedMilliseconds)))
                {
                    // Stop only the doctor instance started here, never an existing Codex process.
                    try { child.Kill(); }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                    // Allow a short cleanup grace after the diagnostic deadline.
                    if (!child.WaitForExit(500))
                        throw new InvalidOperationException("网络诊断尚未退出。已停止本次启动，请稍后重试。");
                    return NetworkStatus.Timeout;
                }
                try
                {
                    int left = Math.Max(0, timeout - (int)budget.ElapsedMilliseconds);
                    if (!Task.WaitAll(new Task[] { stdout, stderr }, left)) return NetworkStatus.Timeout;
                }
                catch (AggregateException) { return NetworkStatus.Failed; }
                // Doctor can return a nonzero exit code while still providing actionable JSON.
                return Parse(stdout.Result);
            }
        }
    }
}
