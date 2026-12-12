using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace SquadMap
{
    internal sealed class MapStyle
    {
        public bool Visible = true, Follow = false, Hostages = true;
        public int Size = 1, Corner = 0, Opacity = 1;
        public static readonly string[] SizeNames = { "小", "中", "大" };
        public static readonly string[] CornerNames = { "右上", "右下", "左下", "左上" };
        public static readonly string[] OpacityNames = { "较淡", "标准", "较深" };

        public int PixelWidth(int w, int h)
        {
            float k = new float[] { 0.8f, 1f, 1.24f }[Size];
            float normal = Math.Max(254, Math.Min(650, Math.Min(h * 0.30f, w * 0.192f)));
            return (int)Math.Max(146,Math.Min(w * 0.56f,Math.Min(h * 0.62f,Math.Round(normal * k))));
        }

        public Point At(Rectangle client, Size bitmap)
        {
            int margin = Math.Max(6, client.Height / 78);
            int left = client.Left + margin;
            int right = client.Right - bitmap.Width - margin;
            int upper = client.Top + margin, lower = client.Bottom - margin - bitmap.Height;
            if (Corner == 3) upper += (int)(client.Height * 0.10f);
            if (Corner == 2) lower -= (int)(client.Height * 0.18f);
            return new Point(Corner < 2 ? right : left, Corner == 0 || Corner == 3 ? upper : lower);
        }
    }

    internal struct Projection
    {
        public const float BaseWidth = 324, MapWidth = 298;
        public readonly float DrawHeight, Height, Zoom, CenterX, CenterY;
        public RectangleF View { get { return new RectangleF(13,41,MapWidth,DrawHeight); } }
        public Projection(Scene scene, bool follow)
        {
            RectangleF bounds = scene.Bounds;
            if (bounds.Width < 1 || bounds.Height < 1) bounds = new RectangleF(0,0,Math.Max(1,scene.Width),Math.Max(1,scene.Height));
            DrawHeight = follow ? 165 : Math.Max(88, Math.Min(188, (float)Math.Ceiling(MapWidth*bounds.Height/bounds.Width)));
            Height = DrawHeight + 54;
            float fullZoom = Math.Min(MapWidth/bounds.Width, DrawHeight/bounds.Height);
            if (!follow)
            {
                CenterX = bounds.Left + bounds.Width*0.5f; CenterY = bounds.Top + bounds.Height*0.5f;
                Zoom = fullZoom;
            }
            else
            {
                Zoom = Math.Max(MapWidth/492f,fullZoom*1.24f);
                // Lead with the available space near a boundary, but leave room for edge arrows.
                CenterX = FollowAxis(scene.Player.X,bounds.Left,bounds.Right,MapWidth/Zoom);
                CenterY = FollowAxis(scene.Player.Y-14,bounds.Top,bounds.Bottom,DrawHeight/Zoom);
            }
        }

        private static float FollowAxis(float pos, float min, float max, float width)
        {
            float center = Math.Max(min + width*0.5f, Math.Min(max - width*0.5f,pos));
            if (max - min <= width) center = (min+max)*0.5f;
            return Math.Max(pos - width*0.29f, Math.Min(pos + width*0.29f, center));
        }
        public PointF Project(float x, float y)
        {
            return new PointF(162f+(x-CenterX)*Zoom,41f+DrawHeight*0.5f+(y-CenterY)*Zoom);
        }

        public PointF Mark(Dot a)
        {
            PointF p = Project(a.X,a.Y);
            // Position is the foot point. Keep dots clear of floors at low zoom.
            p.Y -= Math.Max(4.5f,Math.Min(11f,14*Zoom));
            return p;
        }

        public static string Bearing(float dx, float dy)
        {
            if (Math.Abs(dx) <= 8 && Math.Abs(dy) <= 14) return "身边";
            if (Math.Abs(dy) <= 24) return dx < 0 ? "左侧" : "右侧";
            if (Math.Abs(dx) <= 22) return dy < 0 ? "上方" : "下方";
            if (dy < 0) return dx < 0 ? "左上" : "右上";
            return dx < 0 ? "左下" : "右下";
        }
    }

    // All drawing uses a 324-unit canvas, scaled once for the game client.
    internal sealed class MapRenderer : IDisposable
    {
        private Bitmap image;
        private readonly Font ui = new Font("Microsoft YaHei UI",12f,FontStyle.Bold,GraphicsUnit.Pixel);
        private readonly Font number = new Font("Consolas",15.2f,FontStyle.Bold,GraphicsUnit.Pixel);
        private readonly StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        private static readonly Color Ink = Color.FromArgb(255,5,12,22), Text = Color.FromArgb(240,245,250);
        private static readonly Color Cyan = Color.FromArgb(63,237,227), Red = Color.FromArgb(255,77,93), Gold = Color.FromArgb(255,211,94);
        private static readonly Color Muted = Color.FromArgb(187,207,222);
        private static readonly Color Slate = Color.FromArgb(109,143,169);
        private struct Indicator
        {
            public PointF Position;
            public float Angle;
            public float Distance;
        }
        private readonly Indicator[] indicators = new Indicator[36];

        public void Dispose()
        {
            if (image!=null) image.Dispose();
            ui.Dispose(); number.Dispose(); center.Dispose();
        }

        public Bitmap Draw(Scene scene, MapStyle style, int pixelWidth)
        {
            var proj = new Projection(scene,style.Follow);
            float k = pixelWidth/Projection.BaseWidth;
            int height = (int)Math.Ceiling(k*proj.Height);
            if (image == null || image.Width != pixelWidth || image.Height != height)
            {
                if (image!=null) image.Dispose();
                image = new Bitmap(pixelWidth,height,PixelFormat.Format32bppPArgb);
            }
            using (Graphics g = Graphics.FromImage(image))
            {
                g.Clear(Color.Transparent);
                g.PageUnit=GraphicsUnit.Pixel;
                g.ScaleTransform(k,k);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                DrawPanel(g,proj,style);
                DrawHeader(g,scene,style);
                DrawTerrain(g,scene,proj);
                DrawMarkers(g,scene,style,proj);
            }
            return image;
        }

        private static void DrawPanel(Graphics g, Projection p, MapStyle style)
        {
            float h = p.Height;
            var outline = new PointF[]{ new PointF(1,9),new PointF(9,1), new PointF(323,1),
                new PointF(323,h-9),new PointF(315,h-1),new PointF(1,h-1) };
            int alpha = style.Opacity==0 ? 130 : style.Opacity==1 ? 195 : 238;
            using (var fill = new SolidBrush(Color.FromArgb(alpha,6,16,29)))
            using (var border = new Pen(Color.FromArgb(215,103,144,169),1f))
            using (var shadow = new Pen(Color.FromArgb(185,1,6,12),2.2f))
            using (var bar = new SolidBrush(Color.FromArgb(116,12,28,44)))
            using (var accent = new Pen(Cyan,2f))
            using (var separator = new Pen(Color.FromArgb(150,92,140,163),0.9f))
            {
                g.DrawPolygon(shadow,outline); g.FillPolygon(fill,outline);
                g.FillRectangle(bar,2,8,320,22);
                g.DrawPolygon(border,outline);
                g.DrawLine(separator,2,30,322,30);
                g.DrawLine(accent,9,1.2f,55,1.2f);
                g.DrawLine(accent,302,h-1.2f,314,h-1.2f);
            }
            using (var grid = new Pen(Color.FromArgb(28,114,168,191),0.75f))
            {
                float step = p.Zoom*80;
                while (step < 25) step *= 2;
                while (step > 52) step /= 2;
                PointF first = p.Project(0,0);
                float startX = 8 + (((first.X-8)%step) + step)%step;
                float startY = 35 + (((first.Y-35)%step) + step)%step;
                for (float x=startX;x<317;x+=step) g.DrawLine(grid,x,34,x,h-6);
                for (float y=startY;y<h-6;y+=step) g.DrawLine(grid,7,y,317,y);
            }
        }

        private void Label(Graphics g,string text,float x,Color color,bool digits = false)
        {
            using (var ink = new SolidBrush(color)) g.DrawString(text,digits?number:ui,ink,new PointF(x,15.3f),center);
        }

        private void DrawHeader(Graphics g, Scene s, MapStyle style)
        {
            Label(g,style.Follow?"跟随":"全图",30,Cyan);
            using (var divider = new Pen(Color.FromArgb(165,94,129,150),0.9f))
            {
                g.DrawLine(divider,55,9,55,22);
                g.DrawLine(divider,222,9,222,22);
            }
            float x = style.Hostages ? 72 : 106;
            using (var b = new SolidBrush(Red)) g.FillEllipse(b,x-3.4f,12.2f,6.8f,6.8f);
            Label(g,"敌人",x+22,Muted);
            Label(g,s.Enemies.ToString("00",CultureInfo.InvariantCulture),x+51,Text,true);
            if (style.Hostages)
            {
                using (var b = new SolidBrush(Gold)) g.FillPolygon(b,Diamond(150,15.6f,4));
                Label(g,"人质",172,Muted);
                Label(g,s.Civilians.ToString("00",CultureInfo.InvariantCulture),201,Text,true);
            }
            if (!s.Nearest.HasValue)
            {
                Label(g,"暂无敌人",272,Muted);
                return;
            }
            Dot d=s.Nearest.Value;
            float dx=d.X-s.Player.X, dy=d.Y-s.Player.Y;
            Label(g,"最近",245,Muted);
            string bearing = Projection.Bearing(dx,dy);
            float angle=(float)Math.Atan2(dy,dx);
            if (bearing=="左侧" || bearing=="右侧") angle = dx<0 ? (float)Math.PI : 0;
            if (bearing=="身边")
            {
                using (var stroke = new Pen(Red,1.6f)) g.DrawEllipse(stroke,267,11.7f,8,8);
                using (var fill = new SolidBrush(Red)) g.FillEllipse(fill,269.5f,14.2f,3,3);
            }
            else DrawArrow(g,new PointF(271,15.7f),angle,5.4f,Red,false);
            Label(g,bearing,298,Text);
        }

        private static void DrawTerrain(Graphics g, Scene scene, Projection p)
        {
            GraphicsState state = g.Save();
            g.SetClip(new RectangleF(6,34,312,p.Height-40));
            using (var solid = new SolidBrush(Color.FromArgb(225,82,111,138)))
            using (var rim = new Pen(Color.FromArgb(229,160,190,213),0.82f))
            using (var ladder = new Pen(Color.FromArgb(188,109,171,193),0.94f))
            using (var door = new SolidBrush(Color.FromArgb(235,231,145,70)))
            using (var window = new SolidBrush(Color.FromArgb(207,96,199,234)))
            using (var platform = new SolidBrush(Slate))
            using (var passage = new Pen(Color.FromArgb(220,149,173,248),1.4f))
            {
                foreach (var s in scene.Terrain)
                {
                    PointF a = p.Project(s.Box.Left,s.Box.Top);
                    float w = Math.Max(1.5f, s.Box.Width*p.Zoom), h = Math.Max(1.5f, s.Box.Height*p.Zoom);
                    float x=a.X,y=a.Y;
                    if (x+w<4 || y+h<32 || x>320 || y>p.Height) continue;
                    switch (s.Kind)
                    {
                        case Feature.Solid:
                            g.FillRectangle(solid,x,y,w,h);
                            if (w>h) g.DrawLine(rim,x,y,x+w,y);
                            break;
                        case Feature.Ladder:
                            w = Math.Max(3.6f,w);
                            g.DrawLine(ladder,x,y,x,y+h); g.DrawLine(ladder,x+w,y,x+w,y+h);
                            for (float yy = Math.Max(34,y)+2; yy<Math.Min(p.Height,y+h);yy+=3.4f)
                                g.DrawLine(ladder,x,yy,x+w,yy);
                            break;
                        case Feature.Passage:
                            float cx = x+w*0.5f, by=y+h-1;
                            g.DrawLines(passage,new []{new PointF(cx-3.2f,by),new PointF(cx-3.2f,by-6.6f),
                                new PointF(cx+3.2f,by-6.6f),new PointF(cx+3.2f,by)});
                            break;
                        case Feature.Door:
                        case Feature.Fragile:
                            g.FillRectangle(door,x,y,w,h);
                            break;
                        case Feature.Window:
                            g.FillRectangle(window,x,y,w,h);
                            break;
                        case Feature.Platform:
                            g.FillRectangle(platform,x,y,w,Math.Min(h,2.1f));
                            break;
                    }
                }
            }
            g.Restore(state);
        }

        private static PointF[] Diamond(float x,float y,float r)
        {
            return new []{new PointF(x,y-r),new PointF(x+r,y),new PointF(x,y+r),new PointF(x-r,y)};
        }

        private static void DrawArrow(Graphics g, PointF c, float angle, float r, Color color, bool outline)
        {
            float dx = (float)Math.Cos(angle)*r, dy = (float)Math.Sin(angle)*r;
            var points = new PointF[] {new PointF(c.X+dx,c.Y+dy), new PointF(c.X-dx*.75f-dy*.8f,c.Y-dy*.75f+dx*.8f),
                new PointF(c.X-dx*.39f,c.Y-dy*.39f),new PointF(c.X-dx*.75f+dy*.8f,c.Y-dy*.75f-dx*.8f)};
            using (var fill = new SolidBrush(color))
            using (var edge = new Pen(Ink,2.1f) { LineJoin = LineJoin.Round })
            {
                if (outline) g.DrawPolygon(edge,points);
                g.FillPolygon(fill,points);
            }
        }

        private void Edge(PointF player, PointF target, RectangleF view)
        {
            float dx=target.X-player.X, dy=target.Y-player.Y;
            float angle=(float)Math.Atan2(dy,dx);
            int i=(int)Math.Round(angle*indicators.Length/(Math.PI*2)+indicators.Length)%indicators.Length;
            float sq=dx*dx+dy*dy;
            if (sq < 0.001f || (indicators[i].Distance>0 && indicators[i].Distance<sq)) return;
            float tx = Math.Abs(dx)<0.0001f ? float.MaxValue : ((dx>0 ? view.Right:view.Left)-player.X)/dx;
            float ty = Math.Abs(dy)<0.0001f ? float.MaxValue : ((dy>0 ? view.Bottom:view.Top)-player.Y)/dy;
            float t = Math.Min(tx,ty);
            if (t<=0 || t>1) return;
            indicators[i] = new Indicator{Distance=sq,Angle=angle,Position=new PointF(player.X+dx*t,player.Y+dy*t)};
        }

        private void DrawMarkers(Graphics g, Scene s, MapStyle style, Projection projection)
        {
            RectangleF view=projection.View; view.Inflate(1,2);
            Array.Clear(indicators,0,indicators.Length);
            PointF player=projection.Mark(s.Player);
            float r = style.Follow ? 3.95f : Math.Max(2.65f,Math.Min(3.85f,projection.Zoom*4+2));
            using (var black = new SolidBrush(Ink))
            using (var danger = new SolidBrush(Red))
            using (var light = new SolidBrush(Color.FromArgb(255,255,196,183)))
            using (var hostage = new SolidBrush(Gold))
            using (var ring = new Pen(Color.FromArgb(235,255,221,211),1.0f))
            using (var halo = new Pen(Color.FromArgb(197,Cyan),1.15f))
            using (var haloFill = new SolidBrush(Color.FromArgb(130,3,64,69)))
            {
                if (style.Hostages)
                {
                    foreach (Dot actor in s.Actors)
                    {
                        if (actor.Role!=Role.Civilian) continue;
                        PointF p=projection.Mark(actor);
                        if (!view.Contains(p)) continue;
                        g.FillPolygon(black,Diamond(p.X,p.Y,r+1.35f));
                        g.FillPolygon(hostage,Diamond(p.X,p.Y,r+0.35f));
                    }
                }
                foreach (Dot actor in s.Actors)
                {
                    if (!actor.Hostile) continue;
                    PointF p=projection.Mark(actor);
                    if (!view.Contains(p)) { Edge(player,p,view); continue; }
                    float x=p.X, y=p.Y;
                    g.FillEllipse(black,x-r-1,y-r-1,2*r+2,2*r+2);
                    g.FillEllipse(danger,x-r,y-r,2*r,2*r);
                    if (style.Follow && actor.Facing != 0)
                    {
                        float dir = actor.Facing;
                        g.FillPolygon(light,new[]{new PointF(x+dir*(r+2.3f),y),
                            new PointF(x+dir*(r-1),y-2),new PointF(x+dir*(r-1),y+2)});
                    }
                }
                if (s.Nearest.HasValue)
                {
                    PointF q=projection.Mark(s.Nearest.Value);
                    if (view.Contains(q))
                    {
                        float a=r+2.25f;
                        g.DrawArc(ring,q.X-a,q.Y-a,a*2,a*2,215,110);
                        g.DrawArc(ring,q.X-a,q.Y-a,a*2,a*2,35,110);
                    }
                }
                foreach (Indicator e in indicators)
                    if (e.Distance>0) DrawArrow(g,e.Position,e.Angle,4.8f,Red,true);
                foreach (Dot actor in s.Actors)
                {
                    if (actor.Role!=Role.Player) continue;
                    PointF p=projection.Mark(actor);
                    if (!view.Contains(p)) continue;
                    g.FillEllipse(haloFill,p.X-7.6f,p.Y-7.6f,15.2f,15.2f);
                    g.DrawEllipse(halo,p.X-7.6f,p.Y-7.6f,15.2f,15.2f);
                    DrawArrow(g,p,actor.Facing<0?(float)Math.PI:0,5.55f,Cyan,true);
                }
            }
        }
    }
}
