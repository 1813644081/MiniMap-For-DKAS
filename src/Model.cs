using System;
using System.Collections.Generic;
using System.Drawing;

namespace SquadMap
{
    internal enum Role { Civilian = 1, Player = 4, Enemy = 6, Zombie = 7 }
    internal enum Feature { Solid, Platform, Ladder, Door, Window, Passage, Fragile }

    internal struct Dot
    {
        public readonly float X, Y;
        public readonly int Facing;
        public readonly Role Role;
        public bool Hostile { get { return Role == Role.Enemy || Role == Role.Zombie; } }

        public Dot(Role role, float x, float y, int facing)
        {
            Role = role; X = x; Y = y; Facing = Math.Sign(facing);
        }
    }

    internal struct Shape
    {
        public readonly Feature Kind;
        public readonly RectangleF Box;
        public Shape(Feature kind, RectangleF box) { Kind = kind; Box = box; }
    }

    // World positions relative to the actual level origin. Positive Y goes down.
    internal sealed class Scene
    {
        public readonly List<Dot> Actors = new List<Dot>(64);
        public readonly List<Shape> Terrain = new List<Shape>(256);
        public float Width, Height;
        public int Enemies, Civilians, Users;
        public Dot Player;
        public Dot? Nearest;
        public RectangleF Bounds;
        public int Chapter, Mission;

        public void ResetActors()
        {
            Actors.Clear();
            Enemies = Civilians = Users = 0;
            Nearest = null;
            Player = default(Dot);
        }

        public static bool InRange(float v, float low, float high)
        {
            return v >= low && v <= high; // rejects NaN and infinities too
        }

        public void AddActor(int tag, float x, float y, float hp, int facing, bool inactive)
        {
            if (inactive || !(hp > 0) || float.IsInfinity(hp)) return;
            if (!InRange(x,-64,Width + 64) || !InRange(y,-96,Height + 96)) return;
            var p = new Dot((Role)tag, x, y, facing);
            if (p.Role == Role.Player)
            {
                if (Users++ == 0) Player = p;
            }
            else if (p.Hostile) Enemies++;
            else if (p.Role == Role.Civilian) Civilians++;
            else return;
            Actors.Add(p);
        }

        public void UpdateNearest()
        {
            Nearest = null;
            float best = float.MaxValue;
            if (Users == 0) return;
            foreach (Dot a in Actors)
            {
                if (!a.Hostile) continue;
                float x = a.X - Player.X, y = a.Y - Player.Y;
                float distance = x * x + y * y;
                if (distance < best) { best = distance; Nearest = a; }
            }
        }

        // Crop decorative empty rows, keep a jump's worth of headroom. Moving
        // actors can expand the extent during a mission, never collapse it.
        public void UpdateBounds(bool newLevel)
        {
            float t = Height, b = 0, l = Width, r = 0;
            if (!newLevel && Bounds.Width > 0)
            {
                t = Bounds.Top; b = Bounds.Bottom; l = Bounds.Left; r = Bounds.Right;
            }
            else
            {
                foreach (Shape shape in Terrain)
                {
                    RectangleF p = shape.Box;
                    l = Math.Min(l, p.Left);
                    r = Math.Max(r, p.Right);
                    t = Math.Min(t, p.Top);
                    b = Math.Max(b, p.Bottom);
                }
                if (l >= r || t >= b) { l = t = 0; r = Width; b = Height; }
                l = Math.Max(0,l - 24); r = Math.Min(Width,r + 24);
                t = Math.Max(0,t - 42); b = Math.Min(Height,b + 10);
            }
            foreach (Dot a in Actors)
            {
                if (a.X < l) l = Math.Min(l, a.X - 32);
                if (a.X > r) r = Math.Max(r, a.X + 32);
                if (a.Y - 24 < t) t = a.Y - 60;
                if (a.Y > b) b = a.Y + 20;
            }
            Bounds = RectangleF.FromLTRB(l,t,r,b);
        }
    }
}
