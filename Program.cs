using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Program
{
    // 仅使用当前用户的登录启动项。
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ShakeCursor";

    /// <summary>使用物理屏幕坐标，保证不同缩放比例的屏幕上指针位置一致。</summary>
    [DllImport("user32.dll")]
    internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    // 释放从位图创建的托盘图标句柄。
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    /// <summary>启动单实例后台工具，允许从托盘切换自启或直接退出。</summary>
    [STAThread]
    private static void Main()
    {
        bool first;
        using (var instance = new Mutex(true, @"Local\ShakeCursor.MouseLocator", out first))
        {
            if (!first) return;
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // Per-Monitor V2
            Application.EnableVisualStyles();
            using (var window = new PointerWindow())
            using (var menu = new ContextMenuStrip())
            using (var tray = new NotifyIcon())
            using (var image = PointerWindow.DrawArrow(32, false, false))
            {
                var startup = new ToolStripMenuItem("登录时自动启动") { CheckOnClick = true };
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    startup.Checked = key != null && key.GetValue(Name) != null;
                startup.Click += delegate {
                    using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (startup.Checked)
                            key.SetValue(Name, "\"" + Application.ExecutablePath + "\"");
                        else
                            key.DeleteValue(Name, false);
                    }
                };
                menu.Items.Add(startup);
                menu.Items.Add("退出", null, delegate { Application.ExitThread(); });

                IntPtr icon = image.GetHicon();
                try
                {
                    tray.Icon = Icon.FromHandle(icon);
                    tray.Text = "甩动鼠标放大指针";
                    tray.ContextMenuStrip = menu;
                    tray.Visible = true;
                    Application.Run();
                }
                finally
                {
                    tray.Visible = false;
                    DestroyIcon(icon);
                }
            }
        }
    }
}
