using System;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Globalization;
using System.Drawing.Imaging;

[assembly: AssemblyTitle("行动小队小地图")]
[assembly: AssemblyProduct("SquadMap")]
[assembly: AssemblyDescription("《破门而入：行动小队》本地游戏小地图")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace SquadMap
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            bool created;
            using (var wake = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SquadMap_686200_Open",out created))
            {
                if (!created) { wake.Set(); return; }
                try
                {
                    bool diagnostics=Array.IndexOf(args,"--diagnostics")>=0;
                    bool autoStart=Array.IndexOf(args,"--wait")<0 && !diagnostics;
                    using (var ctx=new App(wake,autoStart,diagnostics)) Application.Run(ctx);
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.Message,"行动小队小地图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            }
        }
    }

    internal sealed class App : ApplicationContext
    {
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem status = new ToolStripMenuItem("正在检测游戏");
        private readonly ToolStripMenuItem[] checks = new ToolStripMenuItem[5];
        private readonly ToolStripMenuItem[] groups = new ToolStripMenuItem[3];
        private readonly ToolStripMenuItem launch = new ToolStripMenuItem("用 Steam 启动游戏");
        private readonly MapRenderer renderer = new MapRenderer();
        private readonly OverlayWindow window = new OverlayWindow();
        private readonly Hotkeys hotkeys;
        private readonly Icon appIcon;
        private readonly MapStyle style;
        private readonly EventWaitHandle wake;
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private readonly bool diagnostics;
        private readonly string directory=AppDomain.CurrentDomain.BaseDirectory;
        private bool tryLaunch;
        private long nextAttach, nextSnapshot;
        private int failures;
        private GameFeed game;
        private string lastState="";
        private string lastFrame="";
        private int saved;

        internal App(EventWaitHandle open, bool auto, bool diagnose)
        {
            diagnostics=diagnose;
            tryLaunch=auto;
            wake=open;
            style=diagnostics ? new MapStyle() : Options.Load();
            hotkeys=new Hotkeys(Change);
            appIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            status.Enabled=false; menu.Items.Add(status); menu.Items.Add(new ToolStripSeparator());
            AddCheck(0,"显示小地图");
            AddCheck(1,"跟随玩家");
            AddCheck(4,"标记人质");
            AddGroup(0,"大小",MapStyle.SizeNames,"F8");
            AddGroup(1,"位置",MapStyle.CornerNames,"F9");
            AddGroup(2,"背景深浅",MapStyle.OpacityNames,"");
            menu.Items.Add(new ToolStripSeparator());
            launch.Click += delegate { StartGame(); };
            menu.Items.Add(launch);
            menu.Items.Add("退出小地图",null,delegate { ExitThread(); });
            menu.Opening+=delegate { RefreshChecks(); };
            tray.ContextMenuStrip=menu;
            tray.Icon=appIcon;
            tray.Text="行动小队小地图";
            tray.DoubleClick+=delegate { Change(0); };
            tray.Visible=true;
            timer.Tick+=delegate { Tick(); };
            timer.Interval=30;
            timer.Start();
            Log("Started");
        }

        private void AddCheck(int index,string title)
        {
            var item=new ToolStripMenuItem(title);
            item.ShortcutKeyDisplayString="F"+(6+index);
            item.Click+=delegate { Change(index); };
            checks[index]=item;
            menu.Items.Add(item);
        }
        private void AddGroup(int group,string title,string[] names,string key)
        {
            var parent=new ToolStripMenuItem(title) { ShortcutKeyDisplayString=key };
            groups[group]=parent;
            for (int i=0;i<names.Length;i++)
            {
                int selected=i;
                parent.DropDownItems.Add(names[i],null,delegate {
                    if(group==0) style.Size=selected;
                    else if(group==1) style.Corner=selected;
                    else style.Opacity=selected;
                    Persist();
                });
            }
            menu.Items.Add(parent);
        }
        private void RefreshChecks()
        {
            checks[0].Checked=style.Visible;
            checks[1].Checked=style.Follow;
            checks[4].Checked=style.Hostages;
            for(int group=0;group<groups.Length;group++)
            {
                int selected=group==0 ? style.Size : group==1 ? style.Corner : style.Opacity;
                var items=groups[group].DropDownItems;
                for(int i=0;i<items.Count;i++) ((ToolStripMenuItem)items[i]).Checked=i==selected;
            }
            launch.Enabled=game==null;
        }

        private void Change(int command)
        {
            switch(command)
            {
                case 0: style.Visible=!style.Visible;break;
                case 1: style.Follow=!style.Follow;break;
                case 2: style.Size=(style.Size+1)%3;break;
                case 3: style.Corner=(style.Corner+1)%4;break;
                case 4: style.Hostages=!style.Hostages;break;
                default:return;
            }
            if(!style.Visible) HideMap();
            if(command!=0) Persist();
            Log("F"+(command+6)+" visible="+style.Visible+" follow="+style.Follow+
                " size="+style.Size+" corner="+style.Corner+" hostages="+style.Hostages);
        }
        private void Persist()
        {
            if(!diagnostics && !Options.Save(style)) Hint("设置仅在本次运行有效。");
        }
        private void Hint(string text)
        {
            if(!diagnostics) tray.ShowBalloonTip(4500,"行动小队小地图",text,ToolTipIcon.Info);
        }
        private void Log(string text)
        {
            if(!diagnostics) return;
            try { File.AppendAllText(Path.Combine(directory,"SquadMap-test.log"),DateTime.Now.ToString("HH:mm:ss.fff")+" "+text+Environment.NewLine); }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        private void State(string text)
        {
            if(lastState==text) return;
            status.Text=lastState=text;
            tray.Text="行动小队小地图  ·  "+text;
            Log(text);
        }

        private void StartGame()
        {
            if(game!=null) return;
            try
            {
                using (var child = Process.Start(new ProcessStartInfo("steam://rungameid/686200") { UseShellExecute=true })) { }
            }
            catch(Win32Exception) { Hint("请手动在 Steam 中启动游戏。小地图正在等待游戏。"); }
        }

        private void Attach()
        {
            if(elapsed.ElapsedMilliseconds<nextAttach) return;
            nextAttach=elapsed.ElapsedMilliseconds+900;
            Exception problem=null;
            foreach(var candidate in Process.GetProcessesByName("ActionSquad"))
            {
                using(candidate)
                {
                    if(game!=null) continue;
                    try { game=new GameFeed(candidate.Id); }
                    catch(Win32Exception e) { problem=e; }
                    catch(IOException e) { problem=e; }
                    catch(UnauthorizedAccessException e) { problem=e; }
                    catch(InvalidDataException e) { problem=e; }
                }
            }
            if(game!=null)
            {
                State("已连接，等待本地任务");
                if(tryLaunch) Hint("已连接到游戏。进入本地关卡后显示小地图。F6 显隐，F7 切换全图和跟随。");
                tryLaunch=false; failures=0;
                return;
            }
            if(problem!=null)
            {
                tryLaunch=false;
                if(problem is InvalidDataException || ++failures>=4)
                {
                    string reason = problem is InvalidDataException ? problem.Message : "无法读取游戏。请以相同的普通用户权限运行游戏和小地图。\n"+problem.Message;
                    Log(reason);
                    timer.Stop();
                    if(!diagnostics) MessageBox.Show(reason,"行动小队小地图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    ExitThread();
                }
                return;
            }
            State("等待游戏启动");
            if(tryLaunch)
            {
                tryLaunch=false;
                Hint("正在等待游戏。进入本地关卡后自动显示。按 F6 隐藏，F7 切换视图。");
                StartGame();
            }
        }

        private void HideMap()
        {
            if(window.Visible) window.Hide();
            lastFrame="";
        }

        private void Tick()
        {
            if(wake.WaitOne(0))
            {
                style.Visible=true;
                Hint("小地图已开启。F6 显隐，F7 缩放，F8 大小，F9 位置，F10 人质。右键托盘图标可退出。");
            }
            if(game==null) Attach();
            if(game==null) { timer.Interval=220; return; }
            if(game.Closed)
            {
                HideMap();
                Log("Game closed");
                ExitThread(); return;
            }
            Rectangle client;
            if(!Hotkeys.GetGameRect(game.Id,out client))
            {
                hotkeys.Bind(0); HideMap(); timer.Interval=120;
                State("已连接，游戏处于后台"); return;
            }
            hotkeys.Bind(game.Id);
            if(!style.Visible)
            {
                HideMap(); State("已隐藏，按 F6 恢复"); timer.Interval=90; return;
            }
            FeedStatus step=game.Sample();
            if(step!=FeedStatus.Playing)
            {
                HideMap(); timer.Interval=step==FeedStatus.Loading?60:155;
                switch(step)
                {
                    case FeedStatus.Network: State("联网模式已停用小地图");break;
                    case FeedStatus.Menu: State("等待进入本地关卡");break;
                    case FeedStatus.Result: State("本关已结束");break;
                    case FeedStatus.Loading: State("等待玩家进入关卡");break;
                    default: State("等待游戏初始化");break;
                }
                return;
            }
            timer.Interval=30;
            Scene scene=game.Scene;
            Bitmap frame=renderer.Draw(scene,style,style.PixelWidth(client.Width,client.Height));
            Point pos=style.At(client,frame.Size);
            if(!Hotkeys.GetGameRect(game.Id,out client)) { HideMap(); return; }
            window.Present(frame,pos.X,pos.Y);
            State(hotkeys.Conflict ? "显示中，部分快捷键被占用" : "显示中，F6 隐藏，F7 切换视图");
            if(diagnostics) TraceFrame(frame,scene,pos);
        }

        private void TraceFrame(Bitmap frame,Scene s,Point pos)
        {
            string key=s.Chapter+"-"+s.Mission+" "+s.Terrain.Count+" "+s.Enemies+" "+s.Civilians+" "+style.Follow+" "+style.Hostages+" "+frame.Size+" "+pos;
            if(elapsed.ElapsedMilliseconds<nextSnapshot && key==lastFrame) return;
            Log(string.Format(CultureInfo.InvariantCulture,"Presented {0} player=({1:F1},{2:F1}) nearest=({3:F1},{4:F1})",
                key,s.Player.X,s.Player.Y,s.Nearest.GetValueOrDefault().X,s.Nearest.GetValueOrDefault().Y));
            if(key!=lastFrame && saved<28)
            {
                try { frame.Save(Path.Combine(directory,"frame-"+(++saved).ToString("000")+".png"),ImageFormat.Png); }
                catch(IOException) {} catch(System.Runtime.InteropServices.ExternalException) {}
            }
            lastFrame=key;
            nextSnapshot=elapsed.ElapsedMilliseconds+3000;
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                timer.Stop(); timer.Dispose(); tray.Visible=false; tray.Dispose(); menu.Dispose();
                hotkeys.Dispose(); window.Dispose(); renderer.Dispose(); appIcon.Dispose();
                if(game!=null) game.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
