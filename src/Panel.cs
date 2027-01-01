using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexLink
{
    internal sealed class Dashboard : Form
    {
        readonly TextBox body = new TextBox();
        readonly Label state = new Label();
        readonly ComboBox duration = new ComboBox();
        readonly Button watch, export;
        bool busy, observing, stop, closing;
        internal bool LaunchRequested;
        static readonly Color Ink=Color.FromArgb(23,43,66);
        static readonly Color Teal=Color.FromArgb(0,109,100);

        readonly Label headline=new Label(), hint=new Label();
        readonly FlowLayoutPanel actions=new FlowLayoutPanel();
        readonly Label guide=new Label();
        readonly System.Collections.Generic.List<Button> buttons=new System.Collections.Generic.List<Button>();
        static readonly Color Muted=Color.FromArgb(65,86,105);
        static readonly Color Amber=Color.FromArgb(148,74,5);
        const string Tip="选好时长后开始监测，照常使用 Codex。到期保存后自动退出，也可提前停止查看。";
        string raw="";

        Button Add(FlowLayoutPanel row,string label,Action click,bool primary=false)
        {
            var button=new Button {Text=label,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                Padding=new Padding(10,5,10,5),Margin=new Padding(0,2,9,2),
                BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Ink,
                FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(188,204,216);
            button.Click+=(o,e)=>{
                try { click(); }
                catch(Exception) { state.Text="操作未完成，请检查文件是否已存在或目录是否允许写入。"; }
            };
            row.Controls.Add(button);
            buttons.Add(button);
            return button;
        }

        void Summary(string title,string detail,Color color)
        {
            headline.ForeColor=color;
            headline.Text=title;
            hint.Text=detail;
        }

        static string Explain(string text)
        {
            return text.Replace("   候选端口 ","   可识别端口 ")
                .Replace("无近期启动记录","还没有近期启动记录。通过本窗口启动 Codex 后可查看。")
                .Replace("已观察到应用连接候选入口 · ","应用连接了本机端口 ")
                .Replace("已观察到应用连接指定入口 · ","应用已连接指定代理端口 ")
                .Replace("当前独立预检   ","本次代理检测    端口 ")
                .Replace("端口 取消选择","取消选择").Replace("端口 未确认","未确认")
                .Replace("HTTP 101 · 握手成功","握手成功（HTTP 101）")
                .Replace("候选端口可能包括控制端口，当前结果无法证明历史连通性或全部业务路径。",
                    "仅凭端口连接，无法确认所有对话请求都经过代理。")
                .Replace("近 30 分钟  ·  本地时间，跨会话，最多回看 3 万行 / 24 条传输警告",
                    "历史事件    最近 30 分钟内，可能来自其他对话")
                .Replace("E900   重试或中断，原因未确认","曾重试或中断，原因不明（E900）")
                .Replace("E999  未匹配到传输警告，无法还原断线原因","未找到相关警告，无法确定断线原因（E999）");
        }

        void Display(string text)
        {
            raw=text;  // Preserve the 1.4.0 journal and export format.
            body.Text=Explain(text);
            body.Select(0,0);
        }

        internal Dashboard(bool immediate)
        {
            SuspendLayout();
            Text="CodexLink  1.5.1   ·   连接助手";
            StartPosition=FormStartPosition.CenterScreen;
            Font=new Font("Microsoft YaHei UI",10f);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScroll=true;
            BackColor=Color.FromArgb(241,246,249);
            ForeColor=Ink;
            ClientSize=new Size(800,640);
            MinimumSize=new Size(660,500);
            var grid=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,
                Padding=new Padding(22,14,22,14),MinimumSize=new Size(614,540)};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<8;i++)grid.RowStyles.Add(i==3?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            Controls.Add(grid);
            grid.Controls.Add(new Label {Text="CodexLink    /    连接助手",AutoSize=true,
                Font=new Font(Font.FontFamily,14,FontStyle.Bold),Margin=new Padding(0,0,0,10)},0,0);
            actions.AutoSize=true;
            actions.Dock=DockStyle.Fill;
            actions.Margin=new Padding(0,0,0,12);
            grid.Controls.Add(actions,0,1);
            Add(actions,"启动 Codex",()=>{ LaunchRequested=true; Close(); },true);
            Add(actions,"故障诊断",()=>Diagnose(),true);
            Add(actions,"历史记录",()=>{
                Display(Journal.History());
                Summary("本机历史记录","保留最近 7 天，最多 100 份。这里的异常不代表现在仍在断线。",Ink);
                state.Text="按保存时间从新到旧排列";
                export.Enabled=true;
            });
            Add(actions,"清除记录",()=>{
                if(MessageBox.Show(this,"清除 1.4 和 1.5 共用的本机历史？已导出的文件将保留。",Text,MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                { Journal.Trim(true);Display("");Summary("已清除历史记录","已导出的文件不受影响。",Ink);state.Text="本机历史已清空";export.Enabled=false; }
            });
            Add(actions,"创建启动快捷方式",Installer.Install);
            var summary=new TableLayoutPanel {ColumnCount=1,RowCount=2,AutoSize=true,
                Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(14,10,14,10),Margin=Padding.Empty};
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            summary.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            summary.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headline.Font=new Font(Font.FontFamily,12,FontStyle.Bold);
            headline.AutoSize=hint.AutoSize=true;
            hint.ForeColor=Muted;
            hint.Margin=new Padding(3,5,3,0);
            summary.Controls.Add(headline,0,0);
            summary.Controls.Add(hint,0,1);
            grid.Controls.Add(summary,0,2);
            Summary("遇到反复重连？点击上方「故障诊断」","无需关闭正在运行的 Codex。偶尔断线、想提前记录时，用下方「断线监测」。",Ink);
            var frame=new Panel {Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(17,10,12,8),
                Margin=new Padding(0,1,0,0)};
            body.Dock=DockStyle.Fill;
            body.Multiline=body.ReadOnly=true;
            body.BackColor=Color.White;
            body.ForeColor=Ink;
            body.BorderStyle=BorderStyle.None;
            body.ScrollBars=ScrollBars.Vertical;
            body.AccessibleName="操作说明或检测详情";
            body.Text="日常使用\r\n\r\n启动 Codex    检查代理后打开应用，短时观察连接，然后自动退出。\r\n\r\n故障诊断    检查当前连接，回看最近的重试和网络变化。\r\n\r\n历史记录    查看之前保存的启动、诊断和监测结果。\r\n\r\n创建启动快捷方式    以后从桌面直接启动，保留原来的图标。";
            frame.Controls.Add(body);
            grid.Controls.Add(frame,0,3);
            var footer=new TableLayoutPanel {AutoSize=true,ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,Margin=new Padding(0,4,0,10)};
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            state.AutoSize=true;
            state.Anchor=AnchorStyles.Left;
            state.ForeColor=Muted;
            state.Text="按住 Shift 打开专用图标可进入此窗口";
            footer.Controls.Add(state,0,0);
            var tools=new FlowLayoutPanel {AutoSize=true,Margin=Padding.Empty,WrapContents=false};
            export=Add(tools,"导出当前报告",Export);
            export.Enabled=false;
            footer.Controls.Add(tools,1,0);
            grid.Controls.Add(footer,0,4);
            grid.Controls.Add(new Label {AutoSize=true,Font=new Font(Font,FontStyle.Bold),
                Text="断线监测",Margin=new Padding(0,0,0,4)},0,5);
            guide.AutoSize=true;
            guide.ForeColor=Muted;
            guide.Text=Tip;
            guide.Margin=new Padding(0,0,0,8);
            grid.Controls.Add(guide,0,6);
            var bar=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
            bar.Controls.Add(new Label {Text="监测时长",AutoSize=true,Margin=new Padding(0,10,10,0)});
            duration.AccessibleName="监测时长";
            duration.Margin=new Padding(0,7,12,0);
            duration.DropDownStyle=ComboBoxStyle.DropDownList;
            duration.Items.AddRange(new object[]{"5 分钟","15 分钟","30 分钟"});
            duration.SelectedIndex=1;
            bar.Controls.Add(duration);
            watch=Add(bar,"开始断线监测",()=>{if(observing)stop=true;else Observe();},true);
            grid.Controls.Add(bar,0,7);
            ResumeLayout(true);
            FormClosing+=(o,e)=>{
                if(!busy)return;
                e.Cancel=true;
                if(observing){closing=stop=true;state.Text="正在结束监测…";}
                else state.Text="正在完成诊断，请稍候…";
            };
            Shown+=(o,e)=>{try {Journal.Trim();} catch(Exception){state.Text="历史目录不可用";} if(immediate) Diagnose();};
        }
        void LockControls(bool value)
        {
            busy=value;
            duration.Enabled=!value;
            foreach(Button c in buttons)c.Enabled=!value || (observing && c==watch);
        }

        void Export()
        {
            using(var dlg=new SaveFileDialog { Filter="文本报告|*.txt",InitialDirectory=Journal.Root,
                FileName="CodexLink-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt" })
            {
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                using(var stream=new FileStream(dlg.FileName,FileMode.CreateNew,FileAccess.Write))
                using(var writer=new StreamWriter(stream,Encoding.UTF8)) writer.Write(raw);
                state.Text="已导出本地报告";
            }
        }
        async void Diagnose()
        {
            LockControls(true);
            Summary("正在检查连接…","保持 Codex 打开即可，检测不会重启应用。",Ink);
            state.Text="正在读取当前连接和历史记录…";
            Display("");
            try
            {
                var report=await Task.Run(()=>{
                    var app=StoreApp.Find();
                    string note;
                    int port=Journal.Previous(out note);
                    string stamp=DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
                    var shot=Snapshot.Read(app.Image,null,0,port);
                    string live=stamp+"    "+shot.Text+"\r\n"+note+"\r\n";
                    bool missing=port>0 && shot.Readable && !shot.OldListening;
                    if(missing) live+="E101   上次端口当前未监听，请检查代理客户端\r\n";
                    return new {app,port,missing,live,history=Journal.Timeline()};
                });
                Display(report.live+"\r\n"+report.history);
                bool ready=false;
                state.Text="现场已记录   /   正在独立预检…";
                string check;
                try
                {
                    var route=await Task.Run(()=>Proxy.Discover(choices=>
                        (Proxy.Route)Invoke(new Func<Proxy.Route>(()=>Proxy.Pick(choices)))));
                    check="取消选择，未预检";
                    if(route!=null)
                    {
                        var status=await Task.Run(()=>{route.Validate();return NetworkProbe.Check(report.app.Image,route.Url);});
                        ready=status==NetworkStatus.Ready;
                        check=route.Port+"   "+Snapshot.Status(status);
                        if(report.missing && route.Port!=report.port)
                            check+="\r\nE102   可用入口与上次不同，请保存工作后从专用入口重新启动";
                    }
                }
                catch(Exception) { check="未确认，请检查代理入口或权限"; }
                Display(report.live+"当前独立预检   "+check+"\r\n候选端口可能包括控制端口，当前结果无法证明历史连通性或全部业务路径。\r\n\r\n"+report.history);
                if(report.missing)
                    Summary("上次使用的代理端口已停止监听",ready?"本次握手成功。请核对下方新端口和启动建议。":"请先检查代理软件是否运行，再重新诊断。",Amber);
                else if(ready)
                    Summary("本次代理握手成功","下方历史事件记录的是之前的情况，不代表现在仍在断线。",Teal);
                else Summary("本次未确认握手成功","查看下方检测结果，检查代理是否运行或是否取消了选择。",Amber);
                state.Text=Journal.Save("report",0,raw)?"诊断结束   /   已保存本地摘要":"未能写入历史，请手动导出";
            }
            catch(Exception){Summary("诊断未完成","请检查商店版 Codex 是否已安装，以及访问权限。",Amber);state.Text="可稍后重试";}
            finally {LockControls(false);export.Enabled=body.TextLength>0;}
        }
        async void Observe()
        {
            observing=true;
            stop=closing=false;
            LockControls(true);
            watch.Text="停止监测";
            guide.Text="监测期间可以最小化窗口。提前停止可查看报告，到期保存成功后自动退出。";
            Summary("正在监测连接…","照常使用 Codex 即可。只有连接状态变化时，才会新增一行。",Teal);
            Display("");
            bool finish=false;
            try
            {
                var app=StoreApp.Find();
                var span=TimeSpan.FromMinutes(new[]{5,15,30}[duration.SelectedIndex]);
                long since=DateTimeOffset.Now.ToUnixTimeSeconds();
                var clock=Stopwatch.StartNew();
                string previous=null;
                var changes=new System.Collections.Generic.Queue<string>();
                while(!stop && clock.Elapsed<span)
                {
                    var shot=await Task.Run(()=>Snapshot.Read(app.Image,null,0,0));
                    string now=shot.Text+"   候选端口 "+String.Join(", ",shot.Ports.Take(16));
                    if(previous!=now)
                    {
                        changes.Enqueue(DateTime.Now.ToString("HH:mm:ss")+"   "+now);
                        if(changes.Count>100)changes.Dequeue();
                        Display(String.Join("\r\n",changes));
                        body.Select(body.TextLength,0);
                        body.ScrollToCaret();
                        previous=now;
                    }
                    var left=span-clock.Elapsed;
                    headline.Text="正在监测连接    ·    剩余 "+(left>TimeSpan.Zero?left:TimeSpan.Zero).ToString(@"mm\:ss");
                    state.Text="保留最近 100 次状态变化，未新增记录时监测仍在进行";
                    await Task.Delay(1000);
                }
                headline.Text="正在整理监测报告…";
                state.Text="正在查询监测期间的历史事件…";
                Display(raw+"\r\n\r\n"+await Task.Run(()=>Journal.Timeline(since)));
                body.Text=body.Text.Replace("历史事件    最近 30 分钟内","历史事件    本次监测期间");
                bool saved=Journal.Save("watch",0,raw);
                Summary("监测已结束","报告先列出连接变化，再列出监测期间查到的历史事件。",Ink);
                state.Text=saved?"已保存到历史记录":"未能写入历史，请手动导出";
                finish=!stop && saved;
            }
            catch(Exception){Summary("监测未完成","请检查商店版 Codex 及系统权限。",Amber);state.Text="监测已停止";}
            finally {observing=false; LockControls(false);watch.Text="开始断线监测";guide.Text=Tip;export.Enabled=body.TextLength>0;}
            if(finish || closing)Close();
        }
    }
}

