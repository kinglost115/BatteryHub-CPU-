using System;
using System.Text;
using System.IO;

namespace LaptopPower {
    internal static class MeterTests {
        const int s=48,r=48+392;
        const long date=1800000000;
        static void Put(byte[] b,int pos,byte[] data){Buffer.BlockCopy(data,0,b,pos,data.Length);}
        static void Text(byte[] b,int pos,string msg){Put(b,pos,Encoding.ASCII.GetBytes(msg+"\0"));}
        static byte[] Map(string label,string unit,double watts,string group="CPU [#0]: Sample processor"){
            var b=new byte[r+460];
            int[] fields={0x48576953,2,1,(int)date,0,s,392,1,r,460,1,2000};
            for(int i=0;i<fields.Length;i++)Put(b,i*4,BitConverter.GetBytes(fields[i]));
            Text(b,s+8,group);Put(b,r,BitConverter.GetBytes(5));Text(b,r+12,label);Text(b,r+140,"CPU Package Power");
            Text(b,r+268,unit);Put(b,r+284,BitConverter.GetBytes(watts));
            return b;
        }
        static double? Parse(byte[] b){return SharedSensors.Parse(b,date,new StringBuilder());}
        internal static void Run(Action<bool,string> test){
            var note=PowerSources.StartupNote("测试\r\nWindows \"meter\"\\test\nHWiNFO");
            test(note.StartsWith("{\"log\":\"")&&note.EndsWith("\"}")&&!note.Contains("\n")&&!note.Contains("\\")&&note.Split('"').Length==5,"single safe journal line");
            test(CpuSample.Select(12.7,99.0).Value=="12.7 W","prefer RAPL");
            test(CpuSample.Select(null,4.9).Value=="4.9 W","CPU package alternate");
            test(CpuSample.Select(0,6.1).Source=="HWiNFO","skip invalid RAPL");
            test(CpuSample.Select(double.NaN,double.PositiveInfinity).Value=="暂无读数","unavailable data");
            test(CpuSample.Select(null,null).Widget(false).Contains("CPU 封装"),"keep label on missing data");
            test(CpuSample.Select(5.0,null).Widget(false)=="{\"label\":\"CPU 封装\",\"text\":\"5.0 W\",\"click\":\"click\"}","taskbar text");
            test(!CpuSample.Select(5.0,null).Widget(false).Contains("Hz"),"no refresh rate in taskbar");
            test(CpuSample.Select(null,null).Widget(true).Contains("切换暂停")&&!CpuSample.Select(null,null).Widget(true).Contains("Hz"),"retain switch warning without frequency");
            test(!EmiReader.PackageChannel("Total System Energy")&&!EmiReader.PackageChannel("RAPL_Package0_PSYS"),"no system energy selection");
            test(Parse(Map("CPU Package Power","W",16.0))==16.0,"HWiNFO package accepted");
            test(Parse(Map("CPU Package Power","W",16.0,"Battery: test"))==null,"reject mislabeled group");
            test(Parse(Map("Total System Power","W",26.0))==null,"reject renamed platform counter");
            test(Parse(Map("Charge Rate","W",24.1))==null,"exclude battery flow");
            test(Parse(Map("CPU Package Power","mW",125))==null,"reject wrong unit");
            test(Parse(Map("CPU Package Power","W",0))==null,"reject zero");
            test(Parse(Map("CPU Package Power","W",double.NaN))==null,"invalid package sample");
            test(Parse(Map("GPU ASIC Power","W",7.3))==null,"exclude GPU");
            test(Parse(Map("APU STAPM","W",10.0))==null,"exclude power limits");
            var data=Map("CPU Package Power","W",25);
            test(SharedSensors.Parse(data,date+60,new StringBuilder())==null,"exclude stale source");
            Array.Resize(ref data,r+920);Put(data,40,BitConverter.GetBytes(2));
            Buffer.BlockCopy(data,r,data,r+460,460);
            test(Parse(data)==null,"exclude multiple candidates");
            Put(data,36,BitConverter.GetBytes(int.MaxValue));bool rejected=false;
            try{Parse(data);}catch(InvalidDataException){rejected=true;}
            test(rejected,"reject out of bounds");
            test(EmiReader.Power(100,123,10000000100,20000123)==18.0,"pWh delta to W");
            test(EmiReader.Power(101,22,100,15550000)==null&&EmiReader.Power(5,42,12345,42)==null,"counter reset / stale time");
            byte[] name=Encoding.Unicode.GetBytes("RAPL_Package0_PKG\0");
            byte[] v1=new byte[72+name.Length];Put(v1,70,BitConverter.GetBytes((ushort)name.Length));Put(v1,72,name);
            test(EmiReader.PackageChannel(EmiReader.Channels(1,v1)[0]),"v1 metadata");
            byte[] v2=new byte[74+name.Length];v2[66]=1;Put(v2,72,BitConverter.GetBytes((ushort)name.Length));Put(v2,74,name);
            test(EmiReader.PackageChannel(EmiReader.Channels(2,v2)[0]),"v2 metadata");
            test(EmiReader.PackageChannel("RAPL_Package0_PKG")&&!EmiReader.PackageChannel("RAPL_Package0_Core6_CORE")&&!EmiReader.PackageChannel("RAPL_Package0_PP1"),"only actual package counter");
            var ctr=new EmiReader.Counter("test","RAPL_Package0_PKG",2,1);
            byte[] pair=new byte[32];
            Put(pair,0,BitConverter.GetBytes(9000000000UL));
            Put(pair,16,BitConverter.GetBytes(1000UL));Put(pair,24,BitConverter.GetBytes(100UL));
            test(ctr.Accept(pair,0)==null,"wait for initial package interval");
            Put(pair,0,BitConverter.GetBytes(9000010000UL));
            Put(pair,16,BitConverter.GetBytes(6000001000UL));Put(pair,24,BitConverter.GetBytes(20000100UL));
            test(Math.Abs(ctr.Accept(pair,2000).Value-10.8)<1e-7,"read second item of core + package buffer");
            test(ctr.Accept(pair,3000)==null,"stale sample unavailable");
            Put(pair,16,BitConverter.GetBytes(9000001000UL));Put(pair,24,BitConverter.GetBytes(40000100UL));
            test(ctr.Accept(pair,38000)==null,"sleep gap reset");
            Put(pair,16,BitConverter.GetBytes(50UL));Put(pair,24,BitConverter.GetBytes(60000100UL));
            test(ctr.Accept(pair,40000)==null,"package counter reset");
            bool shortBuffer=false;
            try{ctr.Accept(new byte[16],42000);}catch(InvalidDataException){shortBuffer=true;}
            test(shortBuffer,"truncated package buffer rejected");
            const string windows="Windows RAPL";
            var boot=new SampleCheck();
            test(boot.Push(null,"")==null&&boot.Push(9,windows)==null&&boot.Push(17,windows)==null,"wait for package summary");
            test(boot.Push(10,windows).Contains("12.0 W")&&boot.Push(100,windows)==null,"only one summary per startup");
            var m=new SampleCheck();for(int i=0;i<4;i++)m.Push(null,"");
            test(m.Push(null,"").Contains("未读到")&&m.Push(null,"")==null,"single unavailable diagnosis");
        }
    }
}
