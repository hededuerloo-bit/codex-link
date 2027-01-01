using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace CodexLink
{
    internal static class ProbeNotice
    {
        internal static string Duration(TimeSpan elapsed)
        {
            return elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " 秒";
        }

        internal static string Caption(NetworkStatus? state, TimeSpan elapsed)
        {
            if (!state.HasValue) return "正在检测网络连接…";
            return (state == NetworkStatus.Ready ? "网络正常  ·  HTTP 101" : "已跳过预检  ·  连接未确认")
                + "  ·  " + Duration(elapsed);
        }

        internal static void Summary(string message)
        {
            using (var view = new Notice("启动后验证   ·   IPv4 TCP"))
            using (var timer = new System.Windows.Forms.Timer { Interval = 2600 })
            {
                view.Status.Text = message;
                timer.Tick += (sender, e) => view.Close();
                timer.Start();
                Application.Run(view);
            }
        }

        private sealed class Notice : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                    return cp;
                }
            }
            internal readonly Label Status;
            internal Notice(string label)
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                BackColor = Color.FromArgb(26,38,56);
                Font = SystemFonts.MessageBoxFont;
                AutoScaleDimensions = new SizeF(96,96);
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(372,86);
                Controls.Add(new Label {
                    Text = "CodexLink   /   " + label, ForeColor = Color.FromArgb(183,201,222),
                    AutoEllipsis = true, UseMnemonic = false, Bounds = new Rectangle(20,15,330,23)
                });
                Status = new Label {
                    Text = Caption(null, TimeSpan.Zero), ForeColor = Color.White,
                    Bounds = new Rectangle(20,44,344,28), AutoEllipsis = true
                };
                Controls.Add(Status);
            }
            protected override void OnLoad(EventArgs e)
            {
                base.OnLoad(e);
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(area.Right - Width - 18, area.Bottom - Height - 18);
            }
        }

        private sealed class State
        {
            internal NetworkStatus Result = NetworkStatus.Failed;
            internal TimeSpan Elapsed;
            internal volatile bool Done;

            internal void Display(string label)
            {
                try
                {
                    using (var form = new Notice(label))
                    using (var timer = new System.Windows.Forms.Timer { Interval = 50 })
                    {
                        bool finished = false;
                        timer.Tick += (sender, args) =>
                        {
                            if (!Done) return;
                            if (finished || (Result != NetworkStatus.Ready && Result != NetworkStatus.Unavailable))
                            {
                                timer.Stop();
                                form.Close();
                                return;
                            }
                            finished = true;
                            form.Status.ForeColor = Result == NetworkStatus.Ready
                                ? Color.FromArgb(104,232,193) : Color.FromArgb(255,211,133);
                            form.Status.Text = Caption(Result, Elapsed);
                            timer.Interval = 2000;
                        };
                        timer.Start();
                        Application.Run(form);
                    }
                }
                catch (Exception) { /* Optional UI must not interrupt startup. */ }
            }
        }

        internal static NetworkStatus Inspect(string label, Func<NetworkStatus> probe, out TimeSpan elapsed)
        {
            var state = new State();
            try
            {
                var thread = new Thread(() => state.Display(label)) { IsBackground = false };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            catch (Exception) { /* Continue the diagnostic without its notice. */ }
            var watch = Stopwatch.StartNew();
            try { return state.Result = probe(); }
            finally
            {
                elapsed = state.Elapsed = watch.Elapsed;
                state.Done = true;
            }
        }
    }
}
