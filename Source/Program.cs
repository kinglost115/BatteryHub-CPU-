using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LaptopPower {
    internal sealed class Runner: ApplicationContext {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        readonly bool addon;
        readonly Options options;
        readonly View view;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly Switch policy=new Switch(new Display(),delegate{return Battery.Read().Ac;});
        readonly Trail graph=new Trail();
        readonly PowerSources sources=new PowerSources();
        CpuSample sample;
        string lastSource;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly StreamWriter stdout;
        NotifyIcon tray;
        Icon savedIcon;
        ContextMenuStrip menu;
        Mutex switchLock;
        bool owns,closing,writeError;
        readonly SampleCheck selfCheck=new SampleCheck();
        long next;
        string previous="";
        Reading battery;
        public Runner(bool host){
            addon=host;
            options=new Options(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,addon?"settings.ini":"portable.ini"));
            view=new View(addon);
            IntPtr handle=view.Handle;
            view.OnScreenChange=delegate{policy.Invalidate();};
            view.OnResume=delegate{policy.Reset();sources.Reset();graph.Rows.Clear();next=0;};
            view.OnSetAuto=delegate(bool value){
                if(value&&MessageBox.Show(view,"启用后会根据当前电源切换内屏，拔电 60 Hz，插电 120 Hz。屏幕可能短暂闪烁。关闭功能会保留当时的模式。","启用内屏自动切换",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return false;
                return Save("AutoHz",value?"1":"0");
            };
            view.OnSetInterval=delegate(string value){return Save("Interval",value);};
            if(addon){
                stdout=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
            }else{
                menu=new ContextMenuStrip();
                menu.Items.Add("查看 CPU 封装功耗",null,delegate{Open();});
                menu.Items.Add("退出",null,delegate{Stop();});
                tray=new NotifyIcon {ContextMenuStrip=menu};
                tray.MouseClick+=delegate(object sender,MouseEventArgs args){if(args.Button==MouseButtons.Left)Open();};
            }
            LockIfNeeded();
            timer.Tick+=delegate{Refresh();};
            timer.Interval=1000;
            timer.Start();
            Refresh();
            if(addon){
                var listener=new Thread(Listen){IsBackground=true,Name="BatteryHub input"};listener.Start();
            } else {tray.Visible=true;view.Open();}
        }
        void LockIfNeeded(){
            if(options.Auto && !owns){
                if(switchLock==null)switchLock=new Mutex(false,@"Local\LaptopPower-AutoHz");
                try{owns=switchLock.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
            }else if(!options.Auto&&owns){switchLock.ReleaseMutex();owns=false;}
        }
        void Listen(){
            try{
                using(var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false),true)){
                    for(;;){
                        string command=input.ReadLine();
                        if(command==null)break;
                        if(command.Length<65536)view.BeginInvoke(new Action<string>(Command),new object[]{command});
                    }
                }
            }catch{}
            try{view.BeginInvoke(new Action(Stop));}catch{}
        }
        void Command(string command){
            if(closing)return;
            if(command=="click")Open();
            else if(command.StartsWith("set ",StringComparison.Ordinal)){
                string data=command.Substring(4);int separator=data.IndexOf(' ');
                Save(separator<0?data:data.Substring(0,separator),separator<0?"":data.Substring(separator+1));
            }
        }
        bool Save(string key,string value){
            bool ok=options.Set(key,value);
            if(!ok && key=="AutoHz" && value=="0"){
                // Even if the local file is read-only, relinquish display control in this process.
                if(owns){switchLock.ReleaseMutex();owns=false;}
            }
            writeError=!ok;
            if(ok&&key=="AutoHz")LockIfNeeded();
            if(key=="Interval")next=0;
            Refresh();
            if(!ok&&!addon)MessageBox.Show(view,"无法保存设置。请把插件解压至可写位置后重试。","CPU 封装功耗与内屏");
            return ok;
        }
        void Open(){policy.Invalidate();Refresh();view.Open();}
        void Refresh(){
            if(closing)return;
            long now=clock.ElapsedMilliseconds;
            bool due=now>=next||battery==null;
            var state=due||owns?Battery.Read():battery;
            battery=state;
            // AC transitions affect the display policy only. Keep sampling the same
            // cumulative CPU counter, including the interval crossing a transition.
            if(due){
                sample=sources.Sample(now);
                if(sample.Watts.HasValue){
                    if(lastSource!=null&&lastSource!=sample.Source)graph.Rows.Clear();
                    lastSource=sample.Source;
                }
                graph.Add(now,sample.Watts);
                view.Sample=sample;view.SourceText=sources.Report;
                if(addon){
                    string note=selfCheck.Push(sample.Watts,sample.Source);
                    if(note!=null){
                        try{stdout.WriteLine(PowerSources.StartupNote(note));}catch{}
                    }
                }
                next=now+options.Interval*1000;
            }
            policy.Tick(now,options.Auto&&owns,state.Ac);
            bool busy=options.Auto&&!owns;
            view.Status=writeError?"无法保存设置，请检查文件夹的写入权限":busy?"切换已暂停，请检查其他实例或重新打开开关":policy.Status;
            view.Fault=busy||policy.Fault||writeError;
            view.Panel=policy.Panel;view.Reading=battery;view.Now=now;view.History=graph;
            view.UpdateControls(options);
            string output=sample.Widget(view.Fault);
            if(!addon)output+="|"+battery.LevelText;
            if(previous!=output){
                previous=output;
                if(addon) {
                    try{stdout.WriteLine(output);}catch{view.BeginInvoke(new Action(Stop));return;}
                }else UpdateTray();
            }
            timer.Interval=owns?1000:options.Interval*1000;
        }
        void UpdateTray(){
            string tip=CpuSample.Label+" "+sample.Value+" · 电池 "+battery.LevelText;
            tray.Text=tip;
            string text=sample.Watts.HasValue?Math.Round(sample.Watts.Value).ToString("0"):"–";
            Icon fresh;
            using(var bmp=new Bitmap(48,48))
            using(var g=Graphics.FromImage(bmp))
            using(var font=new Font("Microsoft YaHei UI",text.Length>2?20:28,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(sample.Watts.HasValue?Color.FromArgb(0,116,103):Color.FromArgb(36,86,171));
                g.DrawString(text,font,Brushes.White,new RectangleF(-2,-1,52,48),format);
                IntPtr handle=bmp.GetHicon();
                try{using(var raw=Icon.FromHandle(handle))fresh=(Icon)raw.Clone();}finally{DestroyIcon(handle);}
            }
            var old=savedIcon;tray.Icon=fresh;savedIcon=fresh;
            if(old!=null)old.Dispose();
        }
        void Stop(){
            if(closing)return;closing=true;timer.Stop();
            if(tray!=null)tray.Visible=false;
            ExitThread();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                timer.Dispose();view.Dispose();
                if(tray!=null)tray.Dispose();if(menu!=null)menu.Dispose();if(savedIcon!=null)savedIcon.Dispose();
                if(owns)switchLock.ReleaseMutex();if(switchLock!=null)switchLock.Dispose();
                if(stdout!=null)try{stdout.Dispose();}catch{}
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] public static int Main(string[] args){
            bool addon=args.Length==1&&args[0]=="--addon";
            if(!addon&&args.Length!=0)return 2;
            try{
                bool first;
                using(var instance=new Mutex(true,@"Local\LaptopPower-"+(addon?"addon":"portable"),out first)){
                    if(!first){
                        if(!addon)MessageBox.Show("程序已运行，左键单击托盘图标即可打开。","CPU 封装功耗与内屏");
                        return 0;
                    }
                    SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    using(var runner=new Runner(addon))Application.Run(runner);
                    return 0;
                }
            } catch(Exception ex) {
                if(addon)Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);
                else MessageBox.Show(ex.Message,"CPU 封装功耗与内屏");
                return 1;
            }
        }
    }
}
