using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopBuddy
{
    public sealed class DesktopIcon
    {
        public string Name;
        public Rectangle Bounds;
        public Rectangle IconBounds;
    }

    public static class DesktopIcons
    {
        public static IntPtr ListViewHandle { get; private set; }
        public static IntPtr DesktopRoot { get; private set; }

        private const int LVM_FIRST = 0x1000;
        private const int LVM_GETITEMCOUNT = LVM_FIRST + 4;
        private const int LVM_GETITEMRECT = LVM_FIRST + 14;
        private const int LVM_GETITEMTEXTW = LVM_FIRST + 115;
        private const uint PROCESS_VM_OPERATION = 0x0008;
        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_VM_WRITE = 0x0020;
        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint MEM_RELEASE = 0x8000;
        private const uint PAGE_READWRITE = 0x04;

        public static List<DesktopIcon> Read()
        {
            var result = new List<DesktopIcon>();
            var listView = FindDesktopListView();
            ListViewHandle = listView;
            DesktopRoot = listView == IntPtr.Zero ? IntPtr.Zero : GetAncestor(listView, 2);
            if (listView == IntPtr.Zero) return result;

            uint processId;
            GetWindowThreadProcessId(listView, out processId);
            var process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, processId);
            if (process == IntPtr.Zero) return result;
            var remote = VirtualAllocEx(process, IntPtr.Zero, new UIntPtr(2048), MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero) { CloseHandle(process); return result; }

            try
            {
                int count = (int)SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                for (int i = 0; i < Math.Min(count, 256); i++)
                {
                    Rectangle bounds = ReadRect(process, remote, listView, i, 0);
                    Rectangle iconBounds = ReadRect(process, remote, listView, i, 1);
                    string name = ReadText(process, remote, listView, i);
                    if (!string.IsNullOrWhiteSpace(name) && !bounds.IsEmpty)
                    {
                        result.Add(new DesktopIcon { Name = name, Bounds = bounds, IconBounds = iconBounds.IsEmpty ? bounds : iconBounds });
                    }
                }
            }
            finally
            {
                VirtualFreeEx(process, remote, UIntPtr.Zero, MEM_RELEASE);
                CloseHandle(process);
            }
            return result;
        }

        private static Rectangle ReadRect(IntPtr process, IntPtr remote, IntPtr listView, int index, int part)
        {
            var input = new byte[16];
            BitConverter.GetBytes(part).CopyTo(input, 0);
            IntPtr written;
            if (!WriteProcessMemory(process, remote, input, input.Length, out written)) return Rectangle.Empty;
            if (SendMessage(listView, LVM_GETITEMRECT, new IntPtr(index), remote) == IntPtr.Zero) return Rectangle.Empty;
            var output = new byte[16];
            IntPtr read;
            if (!ReadProcessMemory(process, remote, output, output.Length, out read)) return Rectangle.Empty;
            int left = BitConverter.ToInt32(output, 0);
            int top = BitConverter.ToInt32(output, 4);
            int right = BitConverter.ToInt32(output, 8);
            int bottom = BitConverter.ToInt32(output, 12);
            var point = new POINT { X = left, Y = top };
            ClientToScreen(listView, ref point);
            return right > left && bottom > top ? new Rectangle(point.X, point.Y, right - left, bottom - top) : Rectangle.Empty;
        }

        private static string ReadText(IntPtr process, IntPtr remote, IntPtr listView, int index)
        {
            var item = new LVITEM { iItem = index, iSubItem = 0, pszText = IntPtr.Add(remote, 512), cchTextMax = 256 };
            byte[] input = StructBytes(item);
            IntPtr written;
            if (!WriteProcessMemory(process, remote, input, input.Length, out written)) return "";
            SendMessage(listView, LVM_GETITEMTEXTW, new IntPtr(index), remote);
            var output = new byte[512];
            IntPtr read;
            if (!ReadProcessMemory(process, IntPtr.Add(remote, 512), output, output.Length, out read)) return "";
            string text = Encoding.Unicode.GetString(output);
            int end = text.IndexOf('\0');
            return end < 0 ? text : text.Substring(0, end);
        }

        private static byte[] StructBytes<T>(T value) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            IntPtr pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(value, pointer, false);
                var bytes = new byte[size];
                Marshal.Copy(pointer, bytes, 0, size);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(pointer); }
        }

        private static IntPtr FindDesktopListView()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr top, IntPtr unused)
            {
                string topClass = GetClass(top);
                if (topClass != "WorkerW" && topClass != "Progman") return true;
                EnumChildWindows(top, delegate(IntPtr child, IntPtr ignored)
                {
                    if (GetClass(child) == "SysListView32" && GetClass(GetParent(child)) == "SHELLDLL_DefView")
                    {
                        found = child;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found;
        }

        private static string GetClass(IntPtr hwnd)
        {
            var text = new StringBuilder(128);
            GetClassName(hwnd, text, text.Capacity);
            return text.ToString();
        }

        public static bool IsDesktopForeground()
        {
            IntPtr foreground = GetForegroundWindow();
            return DesktopRoot != IntPtr.Zero && (foreground == DesktopRoot || foreground == ListViewHandle || GetAncestor(foreground, 2) == DesktopRoot);
        }

        public static bool IsDesktopAtCursor(Point cursor)
        {
            if (ListViewHandle == IntPtr.Zero) return false;
            var hit = WindowFromPoint(new POINT { X = cursor.X, Y = cursor.Y });
            if (hit == ListViewHandle || IsChild(ListViewHandle, hit)) return true;
            return IsDesktopForeground();
        }

        public static Point CursorPosition()
        {
            POINT point;
            GetCursorPos(out point);
            return new Point(point.X, point.Y);
        }

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct LVITEM
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll")] private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint type);
        [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
        [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
    }
}
