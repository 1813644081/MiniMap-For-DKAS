using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SquadMap
{
    internal enum FeedStatus { Unavailable, Menu, Result, Network, Loading, Playing }

    // Steam 686200, build 8023066, Windows 32-bit ActionSquad.exe.
    // This component has no ability to write to the game. Never guess a layout
    // for a different binary. Absolute addresses are valid for this fixed image.
    internal sealed class GameFeed : IDisposable
    {
        public const string Hash = "39AC2873FE5D0539087F75CDAE6CB9328E1E6E833EC0C1BC6958EB38D6FAB885";
        private const uint Level = 0x78fdb0, Online = 0x7822b0 + 0x254;
        private const uint LevelType = 0x617dc0, ActorType = 0x617da8, ShapeType = 0x617d60, ActiveType = 0x617d90;
        private const int MaxActors = 2048, MaxShapes = 8192, MaxActives = 16384;
        private const uint QueryLimited = 0x1000, VMRead = 0x10, Synchronize = 0x100000;
        private readonly SafeProcessHandle process;
#if TEST_FIXTURES
        private readonly Func<uint,int,byte[],bool> sampleData;
        internal GameFeed(Func<uint,int,byte[],bool> fixture) { sampleData=fixture; }
#endif
        public readonly int Id;
        public readonly Scene Scene = new Scene();
        private readonly byte[] buffer = new byte[256], header = new byte[196], tail = new byte[196];
        private readonly byte[] ptrs = new byte[4 * MaxActives];
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private uint lastTerrain, lastProps;
        private int lastWallCount, lastPropCount;
        private float originX, originY;
        private long refreshTerrain;
        private bool fresh = true;
        private readonly System.Collections.Generic.List<Shape> passages = new System.Collections.Generic.List<Shape>();
        private long refreshPassages;
        public bool Closed { get { return process.IsClosed || WaitForSingleObject(process, 0) != 0x102; } }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle h, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(SafeProcessHandle h, uint timeout);
        [DllImport("kernel32.dll")]
        private static extern bool ReadProcessMemory(SafeProcessHandle h, IntPtr address, [Out] byte[] data, UIntPtr length, out UIntPtr n);

        public GameFeed(int pid)
        {
            Id = pid;
            process = OpenProcess(QueryLimited | VMRead | Synchronize, false, pid);
            try
            {
                if (process.IsInvalid) throw new Win32Exception();
                var path = new StringBuilder(1024);
                int len = path.Capacity;
                if (!QueryFullProcessImageName(process, 0, path, ref len)) throw new Win32Exception();
                if (!String.Equals(Path.GetFileName(path.ToString()), "ActionSquad.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("进程名称不匹配。");
                using (var sha = SHA256.Create())
                using (var exe = new FileStream(path.ToString(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (exe.Length != 2658816 || BitConverter.ToString(sha.ComputeHash(exe)).Replace("-","") != Hash)
                        throw new InvalidDataException("游戏版本不匹配，仅适配 Steam Build 8023066。");
                }
            }
            catch { process.Dispose(); throw; }
        }
        public void Dispose() { if(process!=null) process.Dispose(); }

        private bool Read(uint address, int length, byte[] data)
        {
            if (address < 0x10000 || address > 0x7fffffff - length || length <= 0 || length > data.Length) return false;
#if TEST_FIXTURES
            if(sampleData!=null) return sampleData(address,length,data);
#endif
            UIntPtr n;
            return ReadProcessMemory(process, new IntPtr((long)address), data, (UIntPtr)length, out n) && n.ToUInt64() == (ulong)length;
        }

        private static uint U(byte[] b, int offset) { return BitConverter.ToUInt32(b, offset); }
        private static int I(byte[] b, int offset) { return BitConverter.ToInt32(b, offset); }
        private static float F(byte[] b, int offset) { return BitConverter.ToSingle(b, offset); }
        private static bool ObjectPtr(uint v) { return v >= 0x10000 && v < 0x7fff0000 && (v & 3) == 0; }

        private bool ReadList(uint table, int count, int maximum)
        {
            return count == 0 || (count > 0 && count <= maximum && ObjectPtr(table) && Read(table, count*4, ptrs));
        }
        private bool Inactive(uint obj)
        {
            return !Read(obj + 0xd64, 4, buffer) || buffer[0] != 0 || buffer[3] != 0;
        }

        private bool ReadActors(uint table, int count)
        {
            if (!ReadList(table, count, MaxActors)) return false;
            Scene.ResetActors();
            for (int i = 0; i < count; i++)
            {
                uint actor = U(ptrs,i*4);
                if (actor==0) continue;
                if (!ObjectPtr(actor) || !Read(actor, 0x2c, buffer) || U(buffer,0) != ActorType) return false;
                float x = F(buffer,0x24) - originX, y = F(buffer,0x28) - originY;
                if (!Read(actor + 0xd64,4,buffer)) return false;
                if (buffer[0]!=0 || buffer[3]!=0) continue;
                if (!Read(actor + 0x11c4, 4, buffer)) return false;
                int tag = I(buffer,0);
                if (!Read(actor + 0x33ec, 16, buffer)) return false;
                // Actor template Life is the maximum. Current life is stored
                // separately; dead bodies remain in the array with hp <= 0.
                Scene.AddActor(tag,x,y,F(buffer,12),I(buffer,0),false);
            }
            Scene.UpdateNearest();
            return true;
        }

        private bool ReadTerrain(uint table, int count)
        {
            if (!ReadList(table,count,MaxShapes)) return false;
            Scene.Terrain.Clear();
            RectangleF area = new RectangleF(0,0,Scene.Width,Scene.Height);
            for (int i = 0; i < count; i++)
            {
                uint p = U(ptrs,i*4);
                if (!ObjectPtr(p) || !Read(p,0xf4,buffer) || U(buffer,0) != ShapeType) continue;
                if (I(buffer,0x20) == -1) continue; // four synthetic world borders
                int ai = I(buffer,0xf0);
                float x = F(buffer,0x44) - originX, y = F(buffer,0x48) - originY;
                float w = F(buffer,0x54), h = F(buffer,0x58);
                if (!Scene.InRange(x,-65536,Scene.Width) || !Scene.InRange(y,-65536,Scene.Height) ||
                    !Scene.InRange(w,0.1f,65536) || !Scene.InRange(h,0.1f,65536)) continue;
                if (!Read(p + 0xd64,16,buffer) || buffer[0] != 0 || buffer[3] != 0) continue;
                int kind = I(buffer,12);
                Feature role;
                if (ai == 13) role = Feature.Door;
                else if (ai == 14) role = Feature.Window;
                else if (ai == 16) role = Feature.Fragile;
                else if (kind == 3) role = Feature.Ladder;
                else if (kind == 10) role = Feature.Platform;
                else if (kind == 0) role = Feature.Solid;
                else continue;
                RectangleF box = RectangleF.Intersect(area, new RectangleF(x,y,w,h));
                if (box.Width > 0 && box.Height > 0) Scene.Terrain.Add(new Shape(role,box));
            }
            Scene.Terrain.AddRange(passages);
            return true;
        }

        private void ReadPassages(uint table, int count)
        {
            passages.Clear();
            if (!ReadList(table,count,MaxActives)) return;
            for (int i = 0; i < count; ++i)
            {
                uint p = U(ptrs,i*4);
                if (!ObjectPtr(p) || !Read(p,0x2c,buffer) || U(buffer,0) != ActiveType) continue;
                float x = F(buffer,0x24) - originX, y = F(buffer,0x28) - originY;
                if (!Scene.InRange(x,0,Scene.Width) || !Scene.InRange(y,0,Scene.Height)) continue;
                if (!Read(p + 0xb5c,72,buffer) || (buffer[0]!='P' && buffer[0]!='A')) continue;
                int n = 0;
                while (n<72 && (buffer[n] != 0 || buffer[n+1] != 0)) n += 2;
                string action = Encoding.Unicode.GetString(buffer,0,n);
                if (action != "PLAYER_SOLO_TELEPORT" && action != "PLAYER_SOLO_TELEPORT_ELEVATOR" &&
                    action != "ACTIVE_TEAM_TELEPORTER_2FRAMES") continue;
                if (!Inactive(p)) passages.Add(new Shape(Feature.Passage,new RectangleF(x-7,y-22,14,22)));
            }
        }

        private FeedStatus Stop(FeedStatus state)
        {
            fresh = true;
            Scene.ResetActors(); Scene.Terrain.Clear(); passages.Clear();
            return state;
        }

        public FeedStatus Sample()
        {
            if (!Read(Level,4,buffer) || U(buffer,0) != LevelType || !Read(Online,4,buffer))
                return Stop(FeedStatus.Unavailable);
            if (I(buffer,0) != 0) return Stop(FeedStatus.Network);
            if (!Read(Level+0xa0c,0x20,buffer) || buffer[0x10] != 1) return Stop(FeedStatus.Menu);
            if (I(buffer,0) != 0) return Stop(FeedStatus.Result);
            int chapter = I(buffer,0x14), mission = I(buffer,0x18);

            const uint start = 0x17cc;
            const int walls = 0x1850 - (int)start, props = 0x185c - (int)start, actors = 0x1870 - (int)start;
            const int span = actors + 8;
            if (!Read(Level+start,span,header)) return Stop(FeedStatus.Loading);
            float ox = F(header,0), oy = F(header,4), w = F(header,8), h = F(header,12);
            if (!Scene.InRange(ox,-1000000,1000000) || !Scene.InRange(oy,-1000000,1000000) ||
                !Scene.InRange(w,16,1000000) || !Scene.InRange(h,16,1000000)) return Stop(FeedStatus.Loading);

            uint wt = U(header,walls), pt = U(header,props);
            int wc = I(header,walls+4), pc = I(header,props+4);
            bool change = fresh || wt != lastTerrain || pt != lastProps || w!=Scene.Width || h!=Scene.Height ||
                          chapter!=Scene.Chapter || mission!=Scene.Mission || originX!=ox || originY!=oy;
            originX=ox; originY=oy; Scene.Width=w; Scene.Height=h; Scene.Chapter=chapter; Scene.Mission=mission;
            if (!ReadActors(U(header,actors),I(header,actors+4))) return Stop(FeedStatus.Loading);
            long now = clock.ElapsedMilliseconds;
            if (change || wc!=lastWallCount || pc!=lastPropCount || now >= refreshTerrain)
            {
                if (change || pc != lastPropCount || now >= refreshPassages)
                {
                    ReadPassages(pt,pc);
                    refreshPassages = now + 3000;
                }
                if (!ReadTerrain(wt,wc)) return Stop(FeedStatus.Loading);
                lastWallCount=wc; lastPropCount=pc; lastTerrain=wt; lastProps=pt;
                refreshTerrain = now + (wc>1200 ? 500 : 200);
            }

            // Discard a sample if the game changed lists during respawn or a level switch.
            if (!Read(Level+start,span,tail) || U(tail,actors)!=U(header,actors) || I(tail,actors+4)!=I(header,actors+4)
                || U(tail,walls)!=wt || U(tail,props)!=pt || I(tail,walls+4)!=wc || I(tail,props+4)!=pc
                || !Read(Level+0xa0c,0x20,buffer) || buffer[16]!=1 || I(buffer,0x14)!=chapter || I(buffer,0x18)!=mission
                || I(buffer,0)!=0 || !Read(Online,4,buffer) || I(buffer,0)!=0) return Stop(FeedStatus.Loading);
            Scene.UpdateBounds(change);
            fresh = false;
            return Scene.Users == 0 ? FeedStatus.Loading : FeedStatus.Playing;
        }
    }
}
