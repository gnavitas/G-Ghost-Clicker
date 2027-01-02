using System;
using System.Collections.Generic;

namespace GhostClick
{
    public enum MouseButtonType
    {
        Left = 0,
        Right = 1,
        Middle = 2
    }

    public enum MacroEventType
    {
        MouseMove = 0,
        MouseDown = 1,
        MouseUp = 2,
        MouseWheel = 3,
        KeyDown = 4,
        KeyUp = 5
    }

    public class MacroEvent
    {
        public int DelayMs { get; set; }
        public MacroEventType Type { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public MouseButtonType Button { get; set; }
        public int WheelDelta { get; set; }
        public uint VkCode { get; set; }
        public uint ScanCode { get; set; }
        public bool IsExtended { get; set; }
        public string CharText { get; set; }
        public int ModFlags { get; set; }
    }

    public class MacroData
    {
        public int Version { get; set; }
        public string TargetProcess { get; set; }
        public string TargetTitle { get; set; }
        public List<MacroEvent> Events { get; set; }

        public MacroData()
        {
            Version = 1;
            Events = new List<MacroEvent>();
        }
    }

    public class TargetWindowInfo
    {
        public IntPtr TargetHwnd { get; set; }
        public IntPtr RootHwnd { get; set; }
        public string ProcessName { get; set; }
        public string RootTitle { get; set; }
        public string ClassName { get; set; }
        public uint ProcessId { get; set; }

        public bool IsChild
        {
            get { return TargetHwnd != IntPtr.Zero && RootHwnd != IntPtr.Zero && TargetHwnd != RootHwnd; }
        }

        public string DisplayName
        {
            get
            {
                if (TargetHwnd == IntPtr.Zero)
                {
                    return "No target selected";
                }

                string title = string.IsNullOrWhiteSpace(RootTitle) ? ProcessName : RootTitle;
                if (string.IsNullOrWhiteSpace(title))
                {
                    title = ClassName;
                }
                if (title.Length > 28)
                {
                    title = title.Substring(0, 27) + "...";
                }
                return title;
            }
        }

        public string Subtitle
        {
            get
            {
                if (TargetHwnd == IntPtr.Zero)
                {
                    return "Click Pick and select a window or canvas";
                }
                string proc = string.IsNullOrWhiteSpace(ProcessName) ? "unknown" : ProcessName;
                if (IsChild && !string.IsNullOrWhiteSpace(ClassName))
                {
                    return string.Format("{0}  •  {1}", proc, ClassName);
                }
                return proc;
            }
        }

        public static TargetWindowInfo FromHwnd(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return null;
            }

            IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
            if (root == IntPtr.Zero)
            {
                root = hwnd;
            }

            uint pid;
            NativeMethods.GetWindowThreadProcessId(root, out pid);

            TargetWindowInfo info = new TargetWindowInfo();
            info.TargetHwnd = hwnd;
            info.RootHwnd = root;
            info.RootTitle = NativeMethods.GetWindowTitle(root);
            info.ProcessName = NativeMethods.GetProcessName(root);
            info.ClassName = NativeMethods.GetWindowClassName(hwnd);
            info.ProcessId = pid;
            return info;
        }
    }

    public class AutoClickSettings
    {
        public bool IsKeyMode { get; set; }
        public uint VkCode { get; set; }
        public uint ScanCode { get; set; }
        public bool IsExtended { get; set; }
        public string KeyLabel { get; set; }

        public MouseButtonType Button { get; set; }
        public int IntervalMs { get; set; }
        public bool InfiniteLoop { get; set; }
        public int RepeatCount { get; set; }
        public bool UsePinnedPoint { get; set; }
        public int PointX { get; set; }
        public int PointY { get; set; }
        public List<ClickPoint> Points { get; set; }
        public bool UseArea { get; set; }
        public bool HasArea { get; set; }
        public int AreaLeft { get; set; }
        public int AreaTop { get; set; }
        public int AreaRight { get; set; }
        public int AreaBottom { get; set; }

        public AutoClickSettings()
        {
            Button = MouseButtonType.Left;
            VkCode = 0x41; // 'A'
            ScanCode = NativeMethods.MapVirtualKey(0x41, NativeMethods.MAPVK_VK_TO_VSC);
            KeyLabel = "A";
            IntervalMs = 100;
            InfiniteLoop = true;
            RepeatCount = 100;
            Points = new List<ClickPoint>();
        }
    }

    public class ClickPoint
    {
        public int X { get; set; }
        public int Y { get; set; }

        public ClickPoint() { }

        public ClickPoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    public class MacroStats
    {
        public int TotalEvents { get; set; }
        public int Clicks { get; set; }
        public int Drags { get; set; }
        public int Keys { get; set; }
        public int DurationMs { get; set; }

        public static MacroStats Compute(IList<MacroEvent> events)
        {
            MacroStats stats = new MacroStats();
            if (events == null) return stats;
            stats.TotalEvents = events.Count;
            for (int i = 0; i < events.Count; i++)
            {
                MacroEvent ev = events[i];
                stats.DurationMs += ev.DelayMs;
                if (ev.Type == MacroEventType.MouseDown) stats.Clicks++;
                else if (ev.Type == MacroEventType.MouseMove) stats.Drags++;
                else if (ev.Type == MacroEventType.KeyDown) stats.Keys++;
            }
            return stats;
        }
    }
}
