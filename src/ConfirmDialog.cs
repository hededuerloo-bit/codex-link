using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodexLink
{
    internal static class ConfirmDialog
    {
        private sealed class Prompt : Form
        {
            // WinForms can treat the currently focused button as the default.
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key != Keys.Enter && key != Keys.Escape)
                    return base.ProcessCmdKey(ref msg, keyData);

                DialogResult = DialogResult.Cancel;
                return true;
            }
        }

        internal static bool Ask(int[] pids)
        {
            if (pids == null || pids.Length == 0) return false;
            using (var dialog = Create(pids))
                return dialog.ShowDialog() == DialogResult.OK;
        }

        internal static Form Create(int[] pids)
        {
            if (pids == null || pids.Length == 0) throw new ArgumentException(nameof(pids));
            var dialog = new Prompt
            {
                Text = "CodexLink · 确认清理",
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
                Text = "ChatGPT 仍有 " + pids.Length + " 个进程在后台运行",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            });
            grid.Controls.Add(new TextBox
            {
                AccessibleName = "即将结束的 ChatGPT 进程编号",
                Text = "ChatGPT.exe   ·   PID  " + string.Join(", ", pids),
                Multiline = true,
                ReadOnly = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                Size = new Size(418, 68),
                Dock = DockStyle.Top,
                MinimumSize = new Size(418, 68),
                Margin = new Padding(0, 0, 0, 12),
                TabIndex = 1
            });
            grid.Controls.Add(new Label
            {
                Text = "未检测到可见窗口，后台任务仍可能在执行。强制结束这些进程可能中断任务或丢失未保存的内容。\r\n\r\n请确认工作已保存，再清理并通过代理重新启动 ChatGPT。",
                AutoSize = true,
                MaximumSize = new Size(418, 0),
                Margin = new Padding(0, 0, 0, 18)
            });

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.Right,
                Margin = Padding.Empty,
                WrapContents = false,
                TabIndex = 0
            };
            var cancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                MinimumSize = new Size(86, 32),
                Margin = new Padding(0, 0, 10, 0),
                TabIndex = 0
            };
            var confirm = new Button
            {
                Text = "清理并启动",
                DialogResult = DialogResult.OK,
                AutoSize = true,
                MinimumSize = new Size(118, 32),
                Margin = Padding.Empty,
                TabIndex = 1
            };
            actions.Controls.Add(cancel);
            actions.Controls.Add(confirm);
            grid.Controls.Add(actions);
            dialog.Controls.Add(grid);
            dialog.CancelButton = cancel;
            dialog.AcceptButton = cancel;
            dialog.ActiveControl = cancel;
            dialog.ResumeLayout(true);
            return dialog;
        }
    }
}
