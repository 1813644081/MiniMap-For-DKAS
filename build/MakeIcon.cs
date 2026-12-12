using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.Collections.Generic;

internal static class MakeIcon
{
    static byte[] Variant(int size)
    {
        using(var im=new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(im))
        using(var bg=new SolidBrush(Color.FromArgb(9,24,40)))
        using(var player=new SolidBrush(Color.FromArgb(68,240,225)))
        using(var red=new SolidBrush(Color.FromArgb(255,78,92)))
        using(var edge=new Pen(Color.FromArgb(151,199,224),3f))
        using(var wall=new Pen(Color.FromArgb(127,157,184),4))
        using(var mem=new MemoryStream())
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.ScaleTransform(size/64f,size/64f);
            var points=new[]{new Point(3,12),new Point(12,3),new Point(61,3),new Point(61,52),new Point(52,61),new Point(3,61)};
            g.FillPolygon(bg,points);g.DrawPolygon(edge,points);
            g.DrawLine(wall,15,25,53,25);
            g.DrawLine(wall,11,52,47,52);
            g.DrawLine(wall,37,26,37,37);
            g.FillPolygon(player,new[]{new Point(12,29),new Point(31,39),new Point(12,49),new Point(16,39)});
            g.FillEllipse(red,38,8,13,13);
            g.FillEllipse(red,43,36,11,11);
            im.Save(mem,ImageFormat.Png);
            return mem.ToArray();
        }
    }
    static void Main(string[] args)
    {
        int[] sizes={16,24,32,48,64,96,128,256};
        using(var w = new BinaryWriter(File.Create(args[0])))
        {
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            var data=new List<byte[]>();
            foreach(int size in sizes)
            {
                byte[] raw=Variant(size);data.Add(raw);
                w.Write((byte)size);w.Write((byte)size);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);
                w.Write(raw.Length);w.Write(offset);offset+=raw.Length;
            }
            foreach(byte[] raw in data) w.Write(raw);
        }
    }
}
