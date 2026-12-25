using System;
using System.Text;
namespace LaptopPower {
  static class Probe {
    public static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        var d=new Display();var monitor=d.Inspect();var read=Battery.Read();
        var inputs=new PowerSources();
        var sample=inputs.Sample(0);
        System.Threading.Thread.Sleep(2000);
        sample=inputs.Sample(2000);
        Console.WriteLine(sample.Widget(false));
        Console.WriteLine(inputs.Report);
        Console.WriteLine("AC={0} Level={1} Present={2}",read.Ac,read.Level,read.Present);
        Console.WriteLine("Internal panel={0} name={1} {2}x{3} {4} Hz supported={5} status={6}",
           monitor.Panel,monitor.Name,monitor.Width,monitor.Height,monitor.Hz,monitor.Ready,monitor.Problem);
        Console.WriteLine("Matching modes: "+ (d.CheckModes(monitor)??"60 & 120 Hz"));
        if(args.Length==1&&args[0]=="--validate"&&monitor.Ready){
            foreach(int hz in new int[]{60,120})Console.WriteLine(hz+" Hz: "+d.TestMode(monitor,hz));
            Console.WriteLine("After test: "+d.Inspect().Hz+" Hz");
        }
        return 0;
    }
  }
}
