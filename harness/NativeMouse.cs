using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JiMETestHarness
{
    // Real Windows mouse input for hover and click tests (the game and the overlay read the mouse from the OS,
    // so a hover can't be faked inside Unity). This moves the user's actual mouse.
    //
    // Safety: real input goes to whatever window is under the cursor, which may not be the game (e.g. the
    // user's own apps in front of it). Every move brings the game to the front first, and every hover/click
    // is refused unless the window under the cursor belongs to this process.
    public static class NativeMouse
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref Point point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);

        private const uint LeftDown = 0x0002;
        private const uint LeftUp = 0x0004;
        private const int SwRestore = 9;

        private static IntPtr _window;
        private static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

        // Main thread: remember the game window while it's active, since GetActiveWindow is null when it isn't.
        public static void Track()
        {
            var active = GetActiveWindow();
            if (active != IntPtr.Zero)
            {
                _window = active;
            }
        }

        // x, y: game-window pixels from the top-left (gui space). Brings the game to the front first, then
        // checks the game is what's under the cursor.
        public static void MoveTo(float x, float y)
        {
            var window = GameWindow();
            BringToFront(window);
            var point = new Point { X = Mathf.RoundToInt(x), Y = Mathf.RoundToInt(y) };
            if (!ClientToScreen(window, ref point))
            {
                throw new HarnessException("Couldn't map the point to the screen.");
            }
            if (!SetCursorPos(point.X, point.Y))
            {
                throw new HarnessException("Windows refused to move the mouse.");
            }
            RequireGameUnderCursor();
        }

        // A real left click where the cursor is, only if the game is in front and under the cursor. Call off the
        // main thread: down and up must land in different frames for Unity to see a click, so this sleeps between.
        public static void ClickHere()
        {
            RequireGameUnderCursor();
            mouse_event(LeftDown, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(80);
            mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
        }

        // Where Unity currently sees the mouse, in gui space.
        public static Vector2 Position()
        {
            var p = Input.mousePosition;
            return new Vector2(p.x, Screen.height - p.y);
        }

        public static object Focus()
        {
            var window = GameWindow();
            BringToFront(window);
            return new { foreground = IsOwn(GetForegroundWindow()) };
        }

        private static void RequireGameUnderCursor()
        {
            if (!GetCursorPos(out var cursor))
            {
                throw new HarnessException("Couldn't read the mouse position.");
            }
            if (!IsOwn(GetForegroundWindow()) || !IsOwn(WindowFromPoint(cursor)))
            {
                throw new HarnessException("Another window is in front of the game, so real mouse input would go to it. " +
                    "Nothing was clicked. Bring the game to the front (POST /window/focus) and try again.");
            }
        }

        private static void BringToFront(IntPtr window)
        {
            if (IsOwn(GetForegroundWindow()))
            {
                return;
            }
            if (IsIconic(window))
            {
                ShowWindow(window, SwRestore);
            }
            // Windows only lets the foreground thread hand over focus, so borrow its input queue briefly.
            var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var thisThread = GetCurrentThreadId();
            var attached = foregroundThread != thisThread && AttachThreadInput(thisThread, foregroundThread, true);
            try
            {
                BringWindowToTop(window);
                SetForegroundWindow(window);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(thisThread, foregroundThread, false);
                }
            }
            System.Threading.Thread.Sleep(150);
        }

        private static bool IsOwn(IntPtr window)
        {
            if (window == IntPtr.Zero)
            {
                return false;
            }
            GetWindowThreadProcessId(window, out var pid);
            return pid == OwnPid;
        }

        private static IntPtr GameWindow()
        {
            if (_window != IntPtr.Zero)
            {
                return _window;
            }
            var active = GetActiveWindow();
            var window = active != IntPtr.Zero ? active : Process.GetCurrentProcess().MainWindowHandle;
            if (window == IntPtr.Zero)
            {
                throw new HarnessException("Couldn't find the game window.");
            }
            return window;
        }
    }
}
