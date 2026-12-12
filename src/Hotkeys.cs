using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SquadMap
{
    // Bind only the documented shortcuts while the specific game has focus.
    // No input hooks. Leave other applications' key bindings alone.
    internal sealed class Hotkeys : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int X, Y, Right, Bottom; }
        private readonly Action<int> action;
        private int attached;
        private readonly bool[] keys = new bool[5];
        public bool Conflict { get; private set; }

        internal Hotkeys(Action<int> handler)
        {
            action=handler;
            CreateHandle(new CreateParams { Parent=new IntPtr(-3), Caption="SquadMap.Shortcuts" });
        }

        public static bool GetGameRect(int pid,out Rectangle client)
        {
            client=Rectangle.Empty;
            IntPtr w=GetForegroundWindow();
            uint owner;
            GetWindowThreadProcessId(w,out owner);
            if (pid<=0 || owner!=pid || IsIconic(w)) return false;
            Rect rect;
            Point corner = Point.Empty;
            if (!GetClientRect(w,out rect) || !ClientToScreen(w,ref corner) || rect.Right<480 || rect.Bottom<300) return false;
            client = new Rectangle(corner.X,corner.Y,rect.Right,rect.Bottom);
            return true;
        }

        public void Bind(int pid)
        {
            if (pid==attached) return;
            Conflict=false;
            for(int i=0;i<5;i++)
            {
                if (keys[i]) UnregisterHotKey(Handle,i+1);
                keys[i]=pid!=0 && RegisterHotKey(Handle,i+1,0x4000,(uint)Keys.F6+(uint)i);
                if(pid!=0 && !keys[i]) Conflict=true;
            }
            attached=pid;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg==0x312)
            {
                int id=m.WParam.ToInt32();
                Rectangle box;
                if(id>=1 && id<=5 && attached!=0 && GetGameRect(attached,out box)) action(id-1);
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose() { Bind(0); DestroyHandle(); }
    }
}
