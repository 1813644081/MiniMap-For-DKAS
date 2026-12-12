using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SquadMap
{
    // Use on the UI thread. The caller owns the frame and may reuse it after Present.
    internal sealed class OverlayWindow : Form
    {
        private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        private const int WM_NCHITTEST = 0x84, WM_MOUSEACTIVATE = 0x21, HTTRANSPARENT = -1, MA_NOACTIVATE = 3;
        private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        private const uint ULW_ALPHA = 2;
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private IntPtr dc, dib, original, bits;
        private Size bufferSize;

        internal OverlayWindow()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle &= ~WS_EX_APPWINDOW;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST) { m.Result = new IntPtr(HTTRANSPARENT); return; }
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(MA_NOACTIVATE); return; }
            base.WndProc(ref m);
        }

        internal void Present(Bitmap bmp, int screenX, int screenY)
        {
            if (IsDisposed || Disposing) throw new ObjectDisposedException("OverlayWindow");
            if (bmp == null) throw new ArgumentNullException("bmp");
            if (bmp.PixelFormat != PixelFormat.Format32bppPArgb)
                throw new ArgumentException("The frame must use Format32bppPArgb.", "bmp");

            Size size = bmp.Size;
            if (bufferSize != size) AllocateBuffer(size);
            int pitch = checked(size.Width * 4);
            BitmapData data = bmp.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, bmp.PixelFormat);
            try
            {
                if (data.Stride == pitch)
                    CopyMemory(bits, data.Scan0, (UIntPtr)checked((uint)(pitch * size.Height)));
                else
                    for (int y = 0; y < size.Height; ++y)
                        CopyMemory(IntPtr.Add(bits, y * pitch), IntPtr.Add(data.Scan0, y * data.Stride), (UIntPtr)(uint)pitch);
            }
            finally { bmp.UnlockBits(data); }

            Point destination = new Point(screenX, screenY), source = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
            // UpdateLayeredWindow may move the native surface without updating
            // the cached WinForms Bounds. Keep both sizes and positions in sync.
            var target = new Rectangle(destination, size);
            if (Bounds != target) Bounds = target;
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref size, dc, ref source, 0, ref blend, ULW_ALPHA))
                throw new Win32Exception();
            if (!Visible) Show();
            if (!SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER))
                throw new Win32Exception();
        }

        private void AllocateBuffer(Size size)
        {
            ReleaseBuffer();
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf(typeof(BitmapInfoHeader)),
                Width = size.Width, Height = -size.Height, // top-down BGRA
                Planes = 1, BitCount = 32
            };
            try
            {
                dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) throw new Win32Exception();
                dib = CreateDIBSection(dc, ref header, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || bits == IntPtr.Zero) throw new Win32Exception();
                original = SelectObject(dc, dib);
                if (original == IntPtr.Zero) throw new Win32Exception();
                bufferSize = size;
            }
            catch
            {
                ReleaseBuffer();
                throw;
            }
        }

        private void ReleaseBuffer()
        {
            if (original != IntPtr.Zero) SelectObject(dc, original);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            dc = dib = original = bits = IntPtr.Zero;
            bufferSize = Size.Empty;
        }

        protected override void Dispose(bool disposing)
        {
            ReleaseBuffer();
            base.Dispose(disposing);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlendFunction
        {
            internal byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitCount;
            internal uint Compression, SizeImage;
            internal int XPelsPerMeter, YPelsPerMeter;
            internal uint ClrUsed, ClrImportant;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr destDC, ref Point dest, ref Size size,
            IntPtr srcDC, ref Point src, uint colorKey, ref BlendFunction blend, uint flags);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader header, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        private static extern void CopyMemory(IntPtr destination, IntPtr source, UIntPtr bytes);
    }
}
