using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace SquadMap
{
    internal static class Check
    {
        static void Require(bool b,string msg) { if(!b) throw new Exception(msg); }
        static float Num(string x) { return float.Parse(x, CultureInfo.InvariantCulture); }
        static void ModelChecks()
        {
            var s = new Scene { Width=800, Height=528 };
            s.AddActor(4,80,465,121,1,false);
            s.AddActor(1,110,465,100,1,false);
            s.AddActor(6,200,465,0,1,false);
            s.AddActor(6,210,465,-20,1,false);
            s.AddActor(6,190,465,10,1,true);
            s.AddActor(6,182,465,float.NaN,1,false);
            s.AddActor(6,float.NaN,465,20,1,false);
            s.AddActor(6,82,5000,20,1,false);
            s.AddActor(5,86,405,20,1,false);
            s.AddActor(0,96,405,20,1,false);
            s.AddActor(2,92,405,20,1,false);
            s.UpdateNearest();
            Require(!s.Nearest.HasValue && s.Enemies==0 && s.Users==1 && s.Civilians==1,"inactive filter");
            s.AddActor(7,10,385,8,1,false);
            s.AddActor(6,192,465,100,-1,false);
            s.UpdateNearest();
            Require(s.Enemies==2 && s.Nearest.Value.X==10,"distance");
            s.UpdateBounds(true);
            Require(Projection.Bearing(32,-80)=="右上" && Projection.Bearing(-14,72)=="下方" && Projection.Bearing(0,0)=="身边","quadrants");
            Require(Projection.Bearing(-56,-29)=="左上" && Projection.Bearing(-60,5)=="左侧" && Projection.Bearing(23,85)=="右下","quantization");
            s.ResetActors();
            Require(!s.Nearest.HasValue && s.Enemies==0 && s.Users==0 && s.Actors.Count==0,"reset");
            Console.WriteLine("PASS  Actor filters, inactive/dead entries, nearest and bearing");
        }
        static IEnumerable<Scene> Load(string index)
        {
            Scene current = null;
            foreach(string line in File.ReadLines(index))
            {
                string[] x=line.Split('\t');
                if(x[0]=="M")
                {
                    if(current!=null) yield return current;
                    current = new Scene{Width=Num(x[2]),Height=Num(x[3])}; continue;
                }
                float a=Num(x[1]),b=Num(x[2]);
                if(x[0]=="R")
                {
                    Feature f=Feature.Solid;
                    switch(x[5])
                    {
                        case "door": f=Feature.Door;break;
                        case "window": f=Feature.Window;break;
                        case "ladder": f=Feature.Ladder;break;
                        case "platform": f=Feature.Platform;break;
                    }
                    current.Terrain.Add(new Shape(f,new RectangleF(a,b,Num(x[3]),Num(x[4]))));
                }
                else if(x[0]=="S")
                {
                    switch(x[3])
                    {
                        case "portal": current.Terrain.Add(new Shape(Feature.Passage,new RectangleF(a-7,b-22,14,22)));break;
                        case "enemy": current.AddActor(6,a,b,100,-1,false);break;
                        case "hostage": current.AddActor(1,a,b,100,1,false);break;
                        case "start": if(current.Users==0) current.AddActor(4,a,b,100,1,false);break;
                    }
                }
            }
            if(current!=null) yield return current;
        }

        static void Live(bool save)
        {
            using (var r=new MapRenderer())
            using (var game = new GameFeed(Process.GetProcessesByName("ActionSquad")[0].Id))
            {
                var s=game.Scene;
                FeedStatus state=game.Sample();
                Console.WriteLine("state={0}, chapter={1}, mission={2}, terrain={3}, enemies={4}, hostages={5}, players={6}, pos={7},{8}, bounds={9}",
                    state,s.Chapter,s.Mission,s.Terrain.Count,s.Enemies,s.Civilians,s.Users,s.Player.X,s.Player.Y,s.Bounds);
                if(state!=FeedStatus.Playing) return;
                var o=new MapStyle();
                if(save)
                {
                    r.Draw(s,o,432).Save("live-full.png",ImageFormat.Png);
                    o.Follow=true;
                    r.Draw(s,o,432).Save("live-near.png",ImageFormat.Png);
                    o.Follow=false;
                }
                int count=0;
                double sampleMs=0,frameMs=0;
                Stopwatch watch=Stopwatch.StartNew();
                while(count<120)
                {
                    var start=watch.Elapsed.TotalMilliseconds;
                    if(game.Sample()!=FeedStatus.Playing) break;
                    var mid=watch.Elapsed.TotalMilliseconds;
                    r.Draw(s,o,432);
                    var end=watch.Elapsed.TotalMilliseconds;
                    sampleMs+=mid-start;frameMs+=end-mid;
                    count++;
                    Thread.Sleep(15);
                }
                Console.WriteLine("frames={0}, average sample={1:F3}ms, draw={2:F3}ms",count,sampleMs/Math.Max(1,count),frameMs/Math.Max(1,count));
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if(args.Length>0 && args[0]=="live") { Live(true); return; }
            ModelChecks();
#if TEST_FIXTURES
            FeedReplay.Run();
#endif
            int n=0,total=0;
            using (var r=new MapRenderer())
            {
                foreach (var s in Load(args[0]))
                {
                    ++n;
                    if (n==1 && args.Length>1 && args[1]!="--layer")
                    {
                        // A local verification file, containing just the measured actor rows.
                        s.ResetActors();
                        foreach(string entry in File.ReadAllLines(args[1]))
                        {
                            string[] row=entry.Split(' ');
                            if(row.Length<12 || row[5]!="cls") continue;
                            s.AddActor(int.Parse(row[6]),Num(row[2]),Num(row[3])-16000,Num(row[9]),int.Parse(row[11]),false);
                        }
                        Require(s.Enemies==9 && s.Civilians==5 && s.Users==1,"first live sample");
                    }
                    Require(s.Users==1 && s.Terrain.Count>0, "no terrain or start, map "+n);
                    s.UpdateNearest(); s.UpdateBounds(true);
#if TEST_FIXTURES
                    if(n==1 && Array.IndexOf(args,"--layer")>=0)
                    {
                        try { LayerTest.Run(s); }
                        catch(Exception e)
                        {
                            Console.Error.WriteLine(e.GetType().FullName);
                            Console.Error.WriteLine(e.Message);
                            Console.Error.WriteLine(e.StackTrace);
                            Environment.Exit(5);
                        }
                    }
#endif
                    var opt=new MapStyle();
                    foreach (bool follow in new[]{false,true})
                    {
                        opt.Follow=follow;
                        var p=new Projection(s,follow);
                        var view=p.View;view.Inflate(1,2);
                        Require(view.Contains(p.Mark(s.Player)),"player outside map "+n);
                        if(!follow) foreach(var a in s.Actors) Require(view.Contains(p.Mark(a)),"actor outside map "+n);
                        foreach(Size client in new[]{new Size(1280,720),new Size(1920,1080),new Size(2560,1440),new Size(3840,2160)})
                        {
                            int width=opt.PixelWidth(client.Width,client.Height);
                            var image=r.Draw(s,opt,width);
                            Require(image.GetPixel(0,0).A<70,"corner alpha");
                            Require(image.Width==width && image.Height<client.Height*0.45f,"scale");
                            for(int j=0;j<4;j++)
                            {
                                opt.Corner=j;
                                var box=new Rectangle(-123,20,client.Width,client.Height);
                                Require(box.Contains(new Rectangle(opt.At(box,image.Size),image.Size)), "corner "+j);
                            }
                            if((n==1 || n==9 || n==26 || n==77) && (client.Height==1440 || (n==1 && client.Height<1440)))
                                image.Save("map-"+n+"-"+(follow?"close":"full")+"-"+client.Height+".png",ImageFormat.Png);
                            total++;
                        }
                    }
                }
            }
            Console.WriteLine("PASS  {0} local map layouts | {1} rendered frames | {2} corner placements",n,total,total*4);
            Require(n>=84,"expected the 84 campaign maps");
        }
    }
}
