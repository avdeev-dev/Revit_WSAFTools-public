using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace VKiPT.Utilities
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct TkRect { public int Left, Top, Right, Bottom; }

    /// <summary>Вызовы Windows для окна задач (ничего не меняют в Revit).</summary>
    internal static class TkWin
    {
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out TkRect rect);
    }

    /// <summary>
    /// Панель на краю экрана (Windows AppBar — так устроена панель задач Windows). Окно резервирует у системы полосу у левого или правого
    /// края монитора, и система сама сужает развёрнутые окна, в том числе Revit, — панель не перекрывает вид, а занимает своё место.
    /// Полоса резервируется только пока окно открыто; при закрытии, сворачивании Revit и выходе — освобождается.
    /// </summary>
    internal sealed class TkAppBar
    {
        const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
        const int ABE_LEFT = 0, ABE_RIGHT = 2;
        public const int ABN_POSCHANGED = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uCallbackMessage;
            public int uEdge;
            public TkRect rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(int dwMessage, ref APPBARDATA pData);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string lpString);

        /// <summary>Сообщение, которое система присылает окну при изменении панелей на экране.</summary>
        public static readonly int CallbackMessage = RegisterWindowMessage("VKiPT.TasksAppBar");

        bool _registered;
        public bool Registered => _registered;

        static APPBARDATA Data(IntPtr h) =>
            new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = h, uCallbackMessage = CallbackMessage };

        public bool Register(IntPtr h)
        {
            if (_registered) return true;
            var d = Data(h);
            _registered = SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero;
            return _registered;
        }

        public void Remove(IntPtr h)
        {
            if (!_registered) return;
            _registered = false;
            var d = Data(h);
            SHAppBarMessage(ABM_REMOVE, ref d);
        }

        /// <summary>Зарезервировать полосу заданной ширины у края монитора на высоту рабочей области; вернуть итоговый прямоугольник окна.</summary>
        public Rectangle SetPos(IntPtr h, bool right, int width, Rectangle monitor, Rectangle workArea)
        {
            var d = Data(h);
            d.uEdge = right ? ABE_RIGHT : ABE_LEFT;
            d.rc = new TkRect
            {
                Top = workArea.Top, Bottom = workArea.Bottom,
                Left = right ? monitor.Right - width : monitor.Left,
                Right = right ? monitor.Right : monitor.Left + width
            };
            SHAppBarMessage(ABM_QUERYPOS, ref d);               // система учтёт другие панели на этом краю
            if (right) d.rc.Left = d.rc.Right - width; else d.rc.Right = d.rc.Left + width;
            SHAppBarMessage(ABM_SETPOS, ref d);
            return Rectangle.FromLTRB(d.rc.Left, d.rc.Top, d.rc.Right, d.rc.Bottom);
        }
    }
}
