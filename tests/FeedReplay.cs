#if TEST_FIXTURES
using System;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SquadMap
{
    // Isolated byte buffers for the fields consumed by Sample(). No game or
    // external process is opened by the test. Fixtures are not in the release.
    internal sealed class FeedReplay
    {
        private const int L=0x78fdb0, Network=0x782504, Actors=0x100000, Walls=0x110000, Props=0x120000;
        private const int Player=0x200000, Enemy=0x210000, Hostage=0x220000, NewEnemy=0x230000;
        private const int Floor=0x300000, Door=0x310000, Ladder=0x320000, Portal=0x400000;
        private readonly byte[] sample = new byte[0x7a0000];
        private bool switchDuringRead;
        private int denied;
        private void Put(int address,int value) { BitConverter.GetBytes(value).CopyTo(sample,address); }
        private void Put(int address,float value) { BitConverter.GetBytes(value).CopyTo(sample,address); }
        private bool Get(uint address,int length,byte[] target)
        {
            if(denied==address) return false;
            if(switchDuringRead && address==Actors) { Put(L+0x1874,1);switchDuringRead=false; }
            if(address+length>sample.Length) return false;
            Buffer.BlockCopy(sample,(int)address,target,0,length);
            return true;
        }
        private void Entity(int index,int addr,int role,float x,float y,int side,float hp)
        {
            Put(Actors+index*4,addr); Put(addr,0x617da8);
            Put(addr+0x24,x);Put(addr+0x28,y+16000);Put(addr+0x11c4,role);Put(addr+0x33ec,side);
            Put(addr+0x11dc,100f);Put(addr+0x33f8,hp);
        }
        private void Shape(int index,int address,int type,int ai,float x,float y,float w,float h)
        {
            Put(Walls+4*index,address);Put(address,0x617d60);Put(address+0x20,index+400);
            Put(address+0x44,x); Put(address+0x48,16000+y); Put(address+0x54,w);Put(address+0x58,h);
            Put(address+0xd70,type);Put(address+0xf0,ai);
        }
        private void SetUp()
        {
            Put(L,0x617dc0);Put(L+0xa1c,1);Put(L+0xa0c,0);Put(Network,0);
            Put(L+0x17cc,0f);Put(L+0x17d0,16000f);Put(L+0x17d4,800f);Put(L+0x17d8,528f);
            Put(L+0x1870,Actors);Put(L+0x1874,3);Put(L+0x1850,Walls);Put(L+0x1854,3);
            Put(L+0x185c,Props);Put(L+0x1860,1);Put(Props,Portal);Put(Portal,0x617d90);
            Put(Portal+0x24,384f); Put(Portal+0x28,16384f);
            Encoding.Unicode.GetBytes("PLAYER_SOLO_TELEPORT\0").CopyTo(sample,Portal+0xb5c);
            Entity(0,Enemy,6,530.006f,385,-1,100); Entity(1,Hostage,1,539,385,1,100);
            Entity(2,Player,4,68.2f,440.332f,1,121);
            Shape(0,Floor,0,-1,0,465,800,14);Shape(1,Door,0,13,119,431,7,34);Shape(2,Ladder,3,-1,304,385,14,80);
        }
        private static void Assert(bool yes,string cause)
        {
            if (!yes) throw new InvalidOperationException("Replay: "+cause);
        }

        public static void Run() { new FeedReplay().Verify(); }
        private void Verify()
        {
            SetUp();
            using(var feed=new GameFeed(Get))
            {
                Scene s=feed.Scene;
                Assert(feed.Sample()==FeedStatus.Playing && s.Users==1 && s.Enemies==1 && s.Civilians==1,"initial frame");
                Assert(s.Terrain.Count==4 && s.Terrain[1].Kind==Feature.Door && s.Terrain[2].Kind==Feature.Ladder &&
                    s.Terrain[3].Kind==Feature.Passage && s.Terrain[0].Box.Y==465,"terrain and vertical origin");
                Assert(s.Nearest.HasValue && Math.Abs(s.Player.Y-440.332)<0.002 && s.Nearest.Value.Y==385,"foot points");
                Entity(0,Enemy,6,508.028f,385,1,100);Entity(2,Player,4,97.4f,465,-1,121);
                Assert(feed.Sample()==FeedStatus.Playing && s.Nearest.Value.Facing==1 && Math.Abs(s.Nearest.Value.X-508.028)<0.002 &&
                    s.Player.Facing==-1 && s.Player.Y==465,"motion and direction");
                Entity(3,NewEnemy,7,150,465,-1,50);Put(L+0x1874,4);
                Assert(feed.Sample()==FeedStatus.Playing && s.Enemies==2 && s.Nearest.Value.X==150,"reinforcement");
                Put(NewEnemy+0x33f8,-20f);Put(Enemy+0x33f8,0f);sample[Hostage+0xd64]=1;sample[Door+0xd64]=1;
                System.Threading.Thread.Sleep(230);
                Assert(feed.Sample()==FeedStatus.Playing && s.Enemies==0 && s.Civilians==0 && !s.Nearest.HasValue && s.Terrain.Count==3,"casualties/hidden objects");
                Put(Network,1);
                Assert(feed.Sample()==FeedStatus.Network && s.Actors.Count==0 && s.Terrain.Count==0,"online gate");
                Put(Network,0); Put(L+0xa0c,1);
                Assert(feed.Sample()==FeedStatus.Result,"success");
                Put(L+0xa0c,2);
                Assert(feed.Sample()==FeedStatus.Result,"failure");
                Put(L+0xa1c,0);
                Assert(feed.Sample()==FeedStatus.Menu,"menu");
                SetUp(); Put(L+0xa24,1); Put(L+0x17d4,1792f);
                sample[Door+0xd64]=sample[Hostage+0xd64]=0;
                Assert(feed.Sample()==FeedStatus.Playing && s.Width==1792 && s.Mission==1 && s.Terrain.Count==4,"next level");
                denied=Enemy+0x33ec;
                Assert(feed.Sample()==FeedStatus.Loading && s.Enemies==0 && s.Terrain.Count==0,"short read");
                denied=0; switchDuringRead=true;
                Assert(feed.Sample()==FeedStatus.Loading && !s.Nearest.HasValue,"list race");
                Put(L+0x1874,600000);
                Assert(feed.Sample()==FeedStatus.Loading,"invalid count");
                Put(L+0x1874,3);Put(L+0x17d8,float.NaN);
                Assert(feed.Sample()==FeedStatus.Loading,"invalid bounds");
                Put(L,0);
                Assert(feed.Sample()==FeedStatus.Unavailable,"unknown layout");
            }
            Console.WriteLine("PASS  GameFeed replay | motion, facing, door, hostage, reinforcements, results, reload, online gate and damaged samples");
        }
    }
}
#endif
