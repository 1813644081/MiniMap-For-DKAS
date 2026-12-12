#if TEST_FIXTURES
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SquadMap
{
    internal static class LayerTest
    {
        [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr handle,int kind);
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h,int index);

        // Use the exact production bitmap/DIB path. Only our test surface is
        // created, well outside the virtual desktop. Never target a game window.
        internal static void Run(Scene scene)
        {
            Rectangle desktop=SystemInformation.VirtualScreen;
            var origin=new Point(desktop.Left-3000,desktop.Top-3000);
            using (var proc=Process.GetCurrentProcess())
            using (var renderer=new MapRenderer())
            using (var layer=new OverlayWindow())
            {
                var opt=new MapStyle();
                layer.Present(renderer.Draw(scene,opt,432),origin.X,origin.Y);
                const int expected=0x080800a0; // noactivate, layered, transparent, toolwindow
                if((GetWindowLong(layer.Handle,-20)&expected)!=expected || layer.ShowInTaskbar || !layer.TopMost)
                    throw new Exception("Invalid enabled window styles");
                if(layer.Bounds.IntersectsWith(desktop)) throw new Exception("Test should be off-screen");
                int gdi=GetGuiResources(proc.Handle,0);
                Stopwatch clock=Stopwatch.StartNew();
                int count=1500;
                for(int j=0;j<count;j++)
                {
                    opt.Follow=j%200>=100;
                    opt.Hostages=j%72<46;
                    opt.Opacity=(j/230)%3;
                    if(j%150==0) layer.Hide();
                    int width=j%200<100?432:324;
                    var frame=renderer.Draw(scene,opt,width);
                    layer.Present(frame,origin.X+(j%6),origin.Y);
                    Rect native;
                    var target=new Rectangle(origin.X+(j%6),origin.Y,width,frame.Height);
                    if(!GetWindowRect(layer.Handle,out native) ||
                        Rectangle.FromLTRB(native.Left,native.Top,native.Right,native.Bottom)!=target)
                        throw new Exception("Unexpected native bounds at "+j);
                    if(!layer.Visible || layer.Bounds!=target) throw new Exception("Incorrect bounds after resize, frame "+j+" visible "+layer.Visible+" expected "+frame.Size+" actual "+layer.Bounds);
                    if(j%20==0) Application.DoEvents();
                }
                clock.Stop();
                int end=GetGuiResources(proc.Handle,0);
                if(end>gdi+4) throw new Exception("GDI object growth: "+(end-gdi));
                Console.WriteLine("PASS  Off-screen window | {0} frames | GDI {1} -> {2} | {3:F3} ms/frame | resize, hide, show, styles",count,gdi,end,clock.Elapsed.TotalMilliseconds/count);
                layer.Hide();
            }
        }
    }
}
#endif
