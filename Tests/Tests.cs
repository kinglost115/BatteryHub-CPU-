using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LaptopPower {
    internal class Fake : IDisplay {
        internal string Identity="internal:panel,A",Problem="",Error;
        internal int Count,Hz=120,Last;
        internal bool NoChange;
        public MonitorInfo Inspect(){return new MonitorInfo {Name=@"\\.\DISPLAY2",Identity=Identity,Hz=Hz,Width=2880,Height=1800,Problem=Problem};}
        public string Apply(MonitorInfo expected,int hz,Func<bool> valid){
            if(!valid())throw new Exception("unexpected power");
            if(!expected.Ready||!expected.Same(Inspect()))throw new Exception("unsafe screen");
            Count++;Last=hz;
            if(Error==null&&!NoChange)Hz=hz;
            return Error;
        }
    }
    class Tests {
        static int n;
        static void Check(bool b,string test){if(!b)throw new Exception("Failed: "+test);Console.WriteLine("PASS "+test);n++;}
        [STAThread] static int Main(string[] args){
            Console.OutputEncoding=new UTF8Encoding(false);
            var discharge=new Reading(false,76,true);
            var full=new Reading(true,100,true);
            Check(discharge.Ac==false&&discharge.LevelText=="76%","battery status");
            Check(full.Ac==true&&full.LevelText=="100%","AC status");
            Check(new Reading(null,255,false).LevelText=="—","no battery");
            Check(new Reading(true,55,false).Ac==null,"do not switch without battery");
            Check(new Reading(null,39,true).Ac==null,"indeterminate supply");
            Check(Display.Internal(11)&&Display.Internal(6)&&Display.Internal(13)&&Display.Internal(int.MinValue)&&!Display.Internal(10)&&!Display.Internal(5)&&!Display.Internal(15),"only internal connectors");
            bool? supply=false;
            var f=new Fake();
            var sw=new Switch(f,delegate{return supply;});
            sw.Tick(0,false,false);sw.Tick(7000,false,false);
            Check(f.Count==0,"read-only default");
            sw.Tick(8000,true,false);sw.Tick(10000,true,false);
            Check(f.Count==0,"delayed switch");
            sw.Tick(11000,true,false);sw.Tick(13500,true,false);sw.Tick(25000,true,false);
            Check(f.Count==1&&f.Last==60&&!sw.Fault,"single unplug switch");
            supply=true;sw.Tick(26000,true,true);sw.Tick(30000,true,true);sw.Tick(33000,true,true);
            Check(f.Count==2&&f.Last==120&&!sw.Fault,"single reconnect switch");
            f.Hz=60;sw.Invalidate();sw.Tick(35100,true,true);sw.Tick(60000,true,true);
            Check(f.Count==2,"respect later manual changes");
            sw.Tick(61000,true,null);sw.Tick(68000,true,null);
            Check(f.Count==2,"unknown power");
            f=new Fake();supply=false;sw=new Switch(f,delegate{return supply;});
            sw.Tick(0,true,false);sw.Tick(1000,true,true);sw.Tick(2000,true,false);sw.Tick(4000,true,false);
            Check(f.Count==0,"power bounce");
            f.Identity="internal:panel,B";sw.Tick(5100,true,false);
            Check(f.Count==0,"topology recheck");
            f.Problem="clone";sw.Invalidate();sw.Tick(6000,true,false);sw.Tick(18000,true,false);
            Check(f.Count==0,"clone skip");
            f.Problem="dynamic";sw.Invalidate();sw.Tick(19000,true,false);sw.Tick(30000,true,false);
            Check(f.Count==0,"dynamic skip");
            f.Problem="";sw.Invalidate();sw.Tick(31500,true,false);supply=true;sw.Tick(35000,true,false);
            Check(f.Count==0,"last-moment power check");
            supply=false;f.Error="rejected";sw.Tick(36000,true,false);sw.Tick(40500,true,false);sw.Tick(80000,true,false);
            Check(f.Count==1&&sw.Fault,"preflight error latch");
            sw.Tick(82000,false,false);f.Error=null;f.NoChange=true;
            sw.Tick(84000,true,false);sw.Tick(88000,true,false);sw.Tick(91000,true,false);sw.Tick(100000,true,false);
            Check(f.Count==2&&sw.Fault,"no-change verification");
            var trail=new Trail();trail.Add(0,10);trail.Add(2000,null);trail.Add(5000,14);
            Check(trail.Average=="平均 12.0 W","ignore missing samples");
            trail.Add(320000,9);Check(trail.Average=="平均 9.0 W","expire samples");
            string path=Path.Combine(Environment.CurrentDirectory,"settings-test-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                var config=new Options(path);
                Check(!config.Auto&&config.Interval==2,"safe defaults");
                Check(config.Set("place.a.X","123")&&config.Set("AutoHz","1")&&config.Set("Interval","5"),"set host prefs");
                var check=new Options(path);Check(check.Auto&&check.Interval==5&&File.ReadAllText(path).Contains("place.a.X=123"),"reload and preserve layout");
                Check(check.Set("AutoHz","")&&!check.Auto&&!check.Set("AutoHz","2")&&!check.Set("Interval","0")&&!check.Set("Invalid Name","foo")&&!check.Set("floats","a\nb"),"reset, reject invalid settings");
                File.WriteAllLines(path,new string[]{"AutoHz=1","ShowHz=1","Key.details=12345","Monitor=main","FloatMonitor=all","Interval=5","place.0.X=23","Key.other=98"});
                var migrated=new Options(path);
                Check(migrated.Auto&&migrated.Interval==5,"preserve power and interval choices");
                var kept=File.ReadAllLines(path);
                Check(kept.Length==6&&kept[0]=="AutoHz=1"&&kept[1]=="Monitor=main"&&kept[2]=="FloatMonitor=all"&&kept[3]=="Interval=5"&&kept[4]=="place.0.X=23"&&kept[5]=="Key.other=98","remove only obsolete settings");
                string before=File.ReadAllText(path);
                Check(migrated.Set("ShowHz","1")&&migrated.Set("Key.details","1234")&&File.ReadAllText(path)==before,"ignore outdated host messages");
                var reload=new Options(path);
                Check(File.ReadAllText(path)==before&&reload.Auto,"repeat startup leaves clean settings untouched");
                Check(reload.Set("Interval","10")&&!File.ReadAllText(path).Contains("ShowHz")&&!File.ReadAllText(path).Contains("Key.details"),"old options stay removed after saves");
            }finally{if(File.Exists(path))File.Delete(path);}
            MeterTests.Run(Check);
            if(args.Length>0&&args[0]=="--preview"){
                Application.EnableVisualStyles();
                foreach(bool plugin in new[]{true,false})using(var v=new View(plugin)){
                    v.Reading=plugin?discharge:full;v.Panel=f.Inspect();v.Panel.Hz=plugin?60:120;
                    v.Sample=CpuSample.Select(plugin?4.9:15.3,null);
                    v.SourceText=v.Sample.Source;
                    v.History=new Trail();v.Now=300000;v.Auto=plugin;
                    for(int i=0;i<=150;i++)v.History.Add(i*2000,(plugin?5.2:14.1)+Math.Sin(i*.09)+Math.Cos(i*.6)*.8+Math.Abs(Math.Sin(i*.24))*2.3);
                    v.Status=plugin?"当前已是 60 Hz":"仅监测，不改变系统设置";
                    v.UpdateControls(new Options(path));
                    v.Auto=plugin;
                    var handle=v.Handle;
                    foreach(Control child in v.Controls){var h=child.Handle;}
                    using(var bmp=new Bitmap(v.Width,v.Height)){
                        v.DrawToBitmap(bmp,new Rectangle(0,0,v.Width,v.Height));
                        bmp.Save(plugin?"preview-addon.png":"preview-standalone.png",ImageFormat.Png);
                    }
                }
            }
            Console.WriteLine("Passed "+n+" tests.");return 0;
        }
    }
}
