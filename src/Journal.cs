using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CodexLink
{
    internal static class Journal
    {
        internal static readonly string Home=Path.Combine(@"D:\Codex\CodexLink\V1.4",
            System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);
        internal static readonly string Root=Path.Combine(Home,"history");
        static IEnumerable<FileInfo> Files()
        {
            if(!Directory.Exists(Root)) return new FileInfo[0];
            var dir=new DirectoryInfo(Root);
            for(var p=dir;p!=null;p=p.Parent)
                if((p.Attributes&FileAttributes.ReparsePoint)!=0) throw new IOException();
            return dir.GetFiles("*.txt").Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0 &&
                Regex.IsMatch(f.Name,@"^(launch|report|watch)-[0-9]{1,5}-[0-9a-f]{32}\.txt$"))
                .OrderByDescending(f=>f.LastWriteTimeUtc);
        }
        internal static void Trim(bool all=false)
        {
            long bytes=0;
            int n=0;
            foreach(var f in Files())
                if(all || f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-7) ||
                   ++n>100 || (bytes+=f.Length)>1048576) f.Delete();
        }
        internal static bool Save(string type,int port,string text)
        {
            try
            {
                Directory.CreateDirectory(Root);
                Trim();
                string path=Path.Combine(Root,type+"-"+port+"-"+Guid.NewGuid().ToString("N")+".txt");
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,Encoding.UTF8))
                    writer.WriteLine(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")+"  "+text);
                Trim();
                return true;
            }
            catch(Exception) { return false; }
        }
        internal static int Previous(out string note)
        {
            note="无近期启动记录";
            try
            {
                Trim();
                var f=Files().FirstOrDefault(x=>x.Name.StartsWith("launch-"));
                if(f!=null)
                {
                    int port=int.Parse(f.Name.Split('-')[1]);
                    note=f.LastWriteTime.ToString("MM-dd HH:mm")+" · 上次启动端口 "+port;
                    return port;
                }
            }
            catch(Exception) { note="历史记录不可用"; }
            return 0;
        }
        internal static string History()
        {
            Trim();
            var entries=Files().Select(f=>File.ReadAllText(f.FullName)).ToArray();
            return entries.Length==0?"暂无历史记录":String.Join("\r\n",entries);
        }

        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr stmt,IntPtr tail);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern long sqlite3_column_int64(IntPtr stmt,int col);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        // The managed side receives only a timestamp and a numeric category.
        const string Sql=@"WITH recent AS (
            SELECT ts,target,level,feedback_log_body FROM logs ORDER BY id DESC LIMIT 30000
        ), errors AS (
            SELECT ts, lower(substr(feedback_log_body,1,2048)) AS msg FROM recent
            WHERE ts BETWEEN strftime('%s','now')-1800 AND CAST(strftime('%s','now') AS INTEGER)
              AND level IN ('WARN','ERROR') AND target IN
              ('codex_core::responses_retry','codex_api::endpoint::responses_websocket',
               'codex_core::client','codex_api::endpoint::responses','codex_core::stream_events')
        ) SELECT ts,CASE
            WHEN msg LIKE '%10061%' OR msg LIKE '%connection refused%' THEN 103
            WHEN msg LIKE '%403 forbidden%' OR msg LIKE '%status 403%' OR msg LIKE '%status: 403%' THEN 201
            WHEN msg LIKE '%401 unauthorized%' OR msg LIKE '%status 401%' OR msg LIKE '%status: 401%' THEN 202
            WHEN msg LIKE '%429 too many%' OR msg LIKE '%status 429%' OR msg LIKE '%status: 429%' THEN 203
            WHEN msg GLOB '*status 5[0-9][0-9]*' OR msg GLOB '*status: 5[0-9][0-9]*' OR msg LIKE '%bad gateway%' THEN 204
            WHEN msg LIKE '%10054%' OR msg LIKE '%connection reset%' THEN 302
            WHEN msg LIKE '%dns%' OR msg LIKE '%resolve host%' THEN 303
            WHEN msg LIKE '%certificate%' OR msg LIKE '%tls%' THEN 304
            WHEN msg LIKE '%10060%' OR msg LIKE '%timed out%' OR msg LIKE '%timeout%' THEN 301
            WHEN msg LIKE '%retry%' OR msg LIKE '%reconnect%' OR msg LIKE '%disconnect%' THEN 900
            ELSE 999 END FROM errors ORDER BY ts DESC LIMIT 24";
        static string Advice(int code)
        {
            switch(code)
            {
                case 103:return "连接被拒绝，检查目标监听";
                case 201:return "握手或请求被拒绝，核查访问策略";
                case 202:return "认证异常，检查登录";
                case 203:return "请求受限，稍后重试";
                case 204:return "服务或网关错误，核对服务状态";
                case 301:return "超时，检查代理及网络";
                case 302:return "连接重置，来源未知";
                case 303:return "解析异常，检查 DNS";
                case 304:return "TLS 相关，检查证书及系统时间";
                case 900:return "重试或中断，原因未确认";
                case 401:return "休眠或唤醒";
                case 402:return "网络连接状态变化";
                default:return "未分类传输警告";
            }
        }
        static void Transport(List<Tuple<long,int>> list)
        {
            string home=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(String.IsNullOrWhiteSpace(home)) home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            string path=Path.Combine(home,"logs_2.sqlite");
            if(!Path.IsPathRooted(path) || path.StartsWith(@"\\") || !File.Exists(path)) throw new IOException();
            IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
            try
            {
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,1,IntPtr.Zero)!=0 ||
                   sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(Sql+"\0"),-1,out stmt,IntPtr.Zero)!=0)
                    throw new IOException();
                int rc;
                while((rc=sqlite3_step(stmt))==100)
                    list.Add(Tuple.Create(sqlite3_column_int64(stmt,0),(int)sqlite3_column_int64(stmt,1)));
                if(rc!=101) throw new IOException();
            }
            finally
            {
                if(stmt!=IntPtr.Zero) sqlite3_finalize(stmt);
                if(db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
        static void Events(string log,string filter,int code,List<Tuple<long,int>> list)
        {
            var query=new EventLogQuery(log,PathType.LogName,
                "*[System[TimeCreated[timediff(@SystemTime) <= 1800000] and ("+filter+")]]"){ReverseDirection=true};
            using(var reader=new EventLogReader(query))
            for(int i=0;i<12;i++)
            using(var item=reader.ReadEvent())
            {
                if(item==null) break;
                if(item.TimeCreated.HasValue)
                    list.Add(Tuple.Create(new DateTimeOffset(item.TimeCreated.Value).ToUnixTimeSeconds(),code));
            }
        }
        internal static string Timeline(long since=0)
        {
            var list=new List<Tuple<long,int>>();
            var text=new StringBuilder("近 30 分钟  ·  本地时间，跨会话，最多回看 3 万行 / 24 条传输警告\r\n");
            try { Transport(list); }
            catch(Exception) { text.AppendLine("Codex 日志不可用、占用或版本不匹配"); }
            try { Events("System","(Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1) or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=42)",401,list); }
            catch(Exception) { text.AppendLine("电源事件不可用"); }
            try { Events("Microsoft-Windows-NetworkProfile/Operational","EventID=10000 or EventID=10001",402,list); }
            catch(Exception) { text.AppendLine("网络事件不可用"); }
            list.RemoveAll(e=>e.Item1<since);
            if(!list.Any(e=>e.Item2!=401 && e.Item2!=402))
                text.AppendLine("E999  未匹配到传输警告，无法还原断线原因");
            foreach(var e in list.OrderByDescending(x=>x.Item1))
            {
                bool near=e.Item2!=401 && e.Item2!=402 && list.Any(x=>(x.Item2==401 || x.Item2==402) && Math.Abs(x.Item1-e.Item1)<=30);
                text.AppendLine(DateTimeOffset.FromUnixTimeSeconds(e.Item1).ToLocalTime().ToString("HH:mm:ss")+
                    "   E"+e.Item2+"   "+Advice(e.Item2)+(near?" · ±30 秒有系统事件，仅时间关联":""));
            }
            return text.ToString();
        }
    }
}
