using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JiMETestHarness
{
    // Moves the real Windows cursor to a point in the game window, for hover tests (the game and the overlay
    // read the mouse from the OS, so a hover can't be faked inside Unity). This moves the user's actual mouse.
    public static class NativeMouse
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref Point point);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        // x, y: game-window pixels from the top-left (gui space).
        public static void MoveTo(float x, float y)
        {
            var window = GameWindow();
            var point = new Point { X = Mathf.RoundToInt(x), Y = Mathf.RoundToInt(y) };
            if (window == IntPtr.Zero || !ClientToScreen(window, ref point))
            {
                throw new HarnessException("Couldn't find the game window to move the mouse in.");
            }
            if (!SetCursorPos(point.X, point.Y))
            {
                throw new HarnessException("Windows refused to move the mouse.");
            }
        }

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);

        private const uint LeftDown = 0x0002;
        private const uint LeftUp = 0x0004;

        // A real left click where the cursor is. Call off the main thread: down and up must land in
        // different frames for Unity to see a click, so this sleeps between them.
        public static void ClickHere()
        {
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

        private static IntPtr GameWindow()
        {
            var active = GetActiveWindow();
            return active != IntPtr.Zero ? active : Process.GetCurrentProcess().MainWindowHandle;
        }
    }
}
