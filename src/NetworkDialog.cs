using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodexLink
{
    internal static class NetworkDialog
    {
        internal static DialogResult Ask(NetworkStatus status)
        {
            using (var dialog = Create(status))
                return dialog.ShowDialog();
        }

        internal static DialogResult Ask(NetworkStatus status, TimeSpan elapsed)
        {
            using (var dialog = Create(status, elapsed))
                return dialog.ShowDialog();
        }

        internal static Form Create(NetworkStatus status, TimeSpan? elapsed = null)
        {
            string heading, advice;
            switch (status)
            {
                case NetworkStatus.Forbidden:
                    heading = "Codex 连接请求被拒绝（403）";
                    advice = "继续启动可能会反复重连。\r\n建议先在代理软件中更换节点，再点击“重新检测”。";
                    break;
                case NetworkStatus.Unauthorized:
                    heading = "Codex 登录验证未通过（401）";
                    advice = "请检查登录状态。可点击“仍然启动”，在应用中重新登录。";
                    break;
                case NetworkStatus.Timeout:
                    heading = "Codex 网络检测超时";
                    advice = "请检查网络和代理软件是否正常运行，然后点击“重新检测”。";
                    break;
                default:
                    heading = "Codex 未能建立稳定连接";
                    advice = "请检查网络和代理设置，然后点击“重新检测”。继续启动可能会反复重连。";
                    break;
            }

            var dialog = new Form
            {
                Text = "CodexLink · 网络预检",
                Font = SystemFonts.MessageBoxFont,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen,
                ShowIcon = false,
                MaximizeBox = false,
                MinimizeBox = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            dialog.SuspendLayout();
            dialog.AutoScaleDimensions = new SizeF(96F, 96F);
            dialog.AutoScaleMode = AutoScaleMode.Dpi;
            var grid = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(20, 18, 20, 16),
                Margin = Padding.Empty
            };
            grid.Controls.Add(new Label
            {
                Text = heading + (elapsed.HasValue ? "  ·  耗时 " + ProbeNotice.Duration(elapsed.Value) : ""),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            });
            grid.Controls.Add(new Label
            {
                Text = advice,
                AutoSize = true,
                MaximumSize = new Size(390, 0),
                Margin = new Padding(0, 0, 0, 20)
            });
            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.Right,
                Margin = Padding.Empty,
                WrapContents = false
            };
            var cancel = ActionButton("取消", DialogResult.Cancel, 2);
            actions.Controls.Add(ActionButton("重新检测", DialogResult.Retry, 0));
            actions.Controls.Add(ActionButton("仍然启动", DialogResult.Ignore, 1));
            actions.Controls.Add(cancel);
            grid.Controls.Add(actions);
            dialog.Controls.Add(grid);
            dialog.CancelButton = cancel;
            dialog.AcceptButton = cancel;
            dialog.ActiveControl = cancel;
            dialog.ResumeLayout(true);
            return dialog;
        }

        private static Button ActionButton(string text, DialogResult result, int index)
        {
            return new Button
            {
                Text = text,
                DialogResult = result,
                AutoSize = true,
                MinimumSize = new Size(96, 32),
                Margin = new Padding(index == 0 ? 0 : 10, 0, 0, 0),
                TabIndex = index
            };
        }
    }
}
