using System;
using System.Text;
using System.IO;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LaptopPower {
    // No supply or battery data enters this selection or rendering path.
    internal sealed class CpuSample {
        public const string Label="CPU 封装";
        public readonly string Source;
        public readonly double? Watts;
        CpuSample(double? watts,string source){Watts=watts;Source=source;}
        internal static bool Plausible(double w){
            return !double.IsNaN(w)&&!double.IsInfinity(w)&&w>=0.1&&w<1000;
        }
        public static CpuSample Select(double? rapl,double? hwinfo){
            if(rapl.HasValue&&Plausible(rapl.Value))return new CpuSample(rapl,"Windows RAPL");
            if(hwinfo.HasValue&&Plausible(hwinfo.Value))return new CpuSample(hwinfo,"HWiNFO");
            return new CpuSample(null,"");
        }
        public string Value {get{return Watts.HasValue?Watts.Value.ToString("0.0",CultureInfo.InvariantCulture)+" W":"暂无读数";}}
        public string Widget(bool fault){
            string caption=Label;
            if(fault)caption+=" · 切换暂停";
            return "{\"label\":\""+caption+"\",\"text\":\""+Value+"\",\"click\":\"click\"}";
        }
    }

    internal sealed class PowerSources {
        readonly EmiReader emi=new EmiReader();
        public string Report {get;private set;}
        public CpuSample Sample(long now){
            var summary=new StringBuilder();
            double? primary=emi.Sample(now,summary);
            double? secondary=primary.HasValue?null:SharedSensors.Read(summary);
            var current=CpuSample.Select(primary,secondary);
            string name=current.Watts.HasValue?current.Source+"  ·  "+current.Value:"暂无读数";
            Report="CPU 封装功耗   "+name+"\r\n\r\n"+
                "插电和离电时使用相同的 CPU 封装指标。Windows RAPL 以两次累计能量读数的差值计算区间平均功率。启动或唤醒后需要积累两个样本。\r\n\r\n"+
                "当 Windows 封装读数不可用时，只使用 HWiNFO 已共享的 CPU Package Power。两者都不可用时显示“暂无读数”。\r\n\r\n"+
                summary.ToString().TrimEnd();
            return current;
        }
        public void Reset(){emi.Reset();}
        // The startup summary contains only fixed source names and numerical fields.
        internal static string StartupNote(string note){
            return "{\"log\":\"CPU 封装功耗自检  "+note.Replace("\\"," ").Replace("\""," ").Replace("\r"," ").Replace("\n"," ")+"\"}";
        }
    }

    internal sealed class SampleCheck {
        int count,good;
        string stream;
        double total,min=double.MaxValue,max;
        public string Push(double? cpu,string source){
            if(count>=5)return null;
            count++;
            if(cpu.HasValue&&CpuSample.Plausible(cpu.Value)){
                if(stream!=source){stream=source;good=0;total=max=0;min=double.MaxValue;}
                good++;total+=cpu.Value;min=Math.Min(min,cpu.Value);max=Math.Max(max,cpu.Value);
            }
            if(good<3&&count<5)return null;
            count=5;
            if(good==0)return "未读到有效样本";
            return string.Format(CultureInfo.InvariantCulture,
                "{0} · {1} 次有效采样，均值 {2:0.0} W，范围 {3:0.0}–{4:0.0} W",stream,good,total/good,min,max);
        }
    }

    internal sealed class EmiReader {
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint CM_Get_Device_Interface_List_SizeW(out uint size,ref Guid cls,string id,uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint CM_Get_Device_Interface_ListW(ref Guid cls,string id,[Out]char[] data,uint count,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint attributes,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle h,uint op,IntPtr input,int len,[Out]byte[] data,int bytes,out int returned,IntPtr asyncPtr);
        static string[] Devices(){
            Guid cls=new Guid("45bd8344-7ed6-49cf-a440-c276c933b053");
            uint n;
            if(CM_Get_Device_Interface_List_SizeW(out n,ref cls,null,0)!=0||n==0||n>262144)throw new IOException();
            char[] buf=new char[n];
            if(CM_Get_Device_Interface_ListW(ref cls,null,buf,n,0)!=0)throw new IOException();
            return new string(buf).Split(new char[]{'\0'},StringSplitOptions.RemoveEmptyEntries);
        }
        static SafeFileHandle Open(string path) {
            var h=CreateFile(path,0x80000000,3,IntPtr.Zero,3,128,IntPtr.Zero); // GENERIC_READ only
            if(h.IsInvalid){h.Dispose();throw new IOException();}
            return h;
        }
        static byte[] Read(SafeFileHandle h,int code,int size){
            if(size<=0||size>65536||code<0||code>3)throw new InvalidDataException();
            byte[] b=new byte[size];int n;
            if(!DeviceIoControl(h,0x224000u+(uint)code*4,IntPtr.Zero,0,b,size,out n,IntPtr.Zero)||n!=size)
                throw new IOException();
            return b;
        }
        static string Unicode(byte[] data,int start,int size){
            if(size<=0||size%2!=0||size>1024||start+size>data.Length)throw new InvalidDataException();
            return Encoding.Unicode.GetString(data,start,size).TrimEnd('\0').Trim();
        }
        internal static List<string> Channels(int ver,byte[] data) {
            var names=new List<string>();
            if(ver==1&&data.Length>=74){
                if(BitConverter.ToUInt32(data,0)!=0)throw new InvalidDataException();
                names.Add(Unicode(data,72,BitConverter.ToUInt16(data,70)));
            }else if(ver==2&&data.Length>=68){
                int count=BitConverter.ToUInt16(data,66),p=68;
                if(count==0||count>128)throw new InvalidDataException();
                for(int i=0;i<count;i++){
                    if(p+6>data.Length||BitConverter.ToUInt32(data,p)!=0)throw new InvalidDataException();
                    int size=BitConverter.ToUInt16(data,p+4);
                    names.Add(Unicode(data,p+6,size));p+=6+size;
                }
            }else throw new InvalidDataException();
            return names;
        }
        internal static double? Power(ulong energy0,ulong time0,ulong energy1,ulong time1) {
            if(time1<=time0||energy1<=energy0||time1-time0<1000000||time1-time0>300000000)return null;
            // pWh / 100 ns -> W. Both values are cumulative, not the instantaneous draw.
            double w=(energy1-energy0)*0.036/(time1-time0);
            return CpuSample.Plausible(w)?(double?)w:null;
        }
        internal static bool PackageChannel(string name){
            return string.Equals(name.Trim(),"RAPL_Package0_PKG",StringComparison.OrdinalIgnoreCase);
        }
        // A counter has to be tied to its own device AND channel. A processor
        // device may expose both the package and one core, in either order.
        internal sealed class Counter {
            public readonly string Path,Name;
            public readonly int Number,Index;
            ulong prevEnergy,prevTime;
            long lastAt;
            bool primed;
            public int Error;
            public Counter(string path,string name,int number,int index){
                Path=path;Name=name;Number=number;Index=index;
            }
            public double? Accept(byte[] bytes,long now){
                if(Number<1||Index<0||Index>=Number||bytes.Length!=Number*16)throw new InvalidDataException();
                ulong energy=BitConverter.ToUInt64(bytes,Index*16),stamp=BitConverter.ToUInt64(bytes,Index*16+8);
                if(primed&&stamp==prevTime)return null;
                double? value=!primed||now<=lastAt||now-lastAt>30000?null:Power(prevEnergy,prevTime,energy,stamp);
                primed=true;prevEnergy=energy;prevTime=stamp;lastAt=now;
                return value;
            }
            public double? Measure(long now){
                try{
                    using(var h=Open(Path)){
                        byte[] bytes=Read(h,3,Number*16);
                        Error=0;
                        return Accept(bytes,now);
                    }
                }catch{primed=false;Error=1;return null;}
            }
        }
        Counter package;
        string report;
        long scanAt;
        public void Reset(){package=null;scanAt=0;}
        void Scan(long now){
            Reset();scanAt=now+180000;
            int packages=0,miss=0;
            foreach(var device in Devices()){
                try{
                    using(var h=Open(device)){
                        int version=BitConverter.ToUInt16(Read(h,0,2),0);
                        int size=BitConverter.ToInt32(Read(h,1,4),0);
                        var names=Channels(version,Read(h,2,size));
                        for(int i=0;i<names.Count;i++){
                            if(!PackageChannel(names[i]))continue;
                            packages++;package=new Counter(device,names[i],names.Count,i);
                        }
                    }
                }catch{miss++;}
            }
            if(packages==1){
                report="Windows CPU 封装通道   "+package.Name;
                if(miss==0)scanAt=long.MaxValue;
            }else{
                package=null;
                report=packages>1?"封装通道不唯一。":"未找到可用的 Windows 封装通道。";
            }
            if(miss>0)report+="  "+miss+" 个计量接口暂不可读。";
        }
        public double? Sample(long now,StringBuilder message){
            try{
                if(now>=scanAt)Scan(now);
                message.AppendLine(report);
                if(package==null)return null;
                var cpu=package.Measure(now);
                if(package.Error!=0){scanAt=Math.Min(scanAt,now+15000);message.AppendLine("CPU 能量计读取失败。");}
                else if(!cpu.HasValue)message.AppendLine("等待新的封装能量样本。");
                return cpu;
            }catch{
                Reset();scanAt=now+60000;report="Windows 计量接口暂不可读。";
                message.AppendLine(report);return null;
            }
        }
    }

    internal static class SharedSensors {
        static string Ansi(byte[] b,int start,int count){
            int n=Array.IndexOf<byte>(b,0,start,count);if(n<0)n=start+count;
            return Encoding.ASCII.GetString(b,start,n-start).Trim();
        }
        static bool Bounds(int offset,int stride,int count,int min,int capacity){
            return offset>=44&&stride>=min&&stride<=4096&&count>0&&count<=16384&&offset+((long)stride*count)<=capacity;
        }
        static int Int(byte[] b,int offset){return BitConverter.ToInt32(b,offset);}
        internal static double? Parse(byte[] b,long unixSeconds,StringBuilder msg){
            double? chip=null;int packages=0;
            if(b.Length<44)throw new InvalidDataException();
            uint signature=BitConverter.ToUInt32(b,0);
            if((signature!=0x48576953&&signature!=0x53695748)||Int(b,4)<1||Int(b,4)>2)throw new InvalidDataException();
            long stamp=BitConverter.ToInt64(b,12);
            if(stamp>unixSeconds+2||stamp<unixSeconds-15){msg.AppendLine("HWiNFO 读数已过期。");return null;}
            int so=Int(b,20),ss=Int(b,24),sc=Int(b,28),ro=Int(b,32),rs=Int(b,36),rc=Int(b,40);
            if(!Bounds(so,ss,sc,264,b.Length)||!Bounds(ro,rs,rc,316,b.Length)||so+(long)sc*ss>ro)
                throw new InvalidDataException();
            for(int j=0;j<rc;j++){
                int at=ro+j*rs;
                if(Int(b,at)!=5||Ansi(b,at+268,16)!="W")continue;
                int sensor=Int(b,at+4);if(sensor<0||sensor>=sc)continue;
                string name=Ansi(b,at+12,128); // English original, never the user-edited name.
                if(!string.Equals(name,"CPU Package Power",StringComparison.OrdinalIgnoreCase))continue;
                string group=Ansi(b,so+ss*sensor+8,128);
                if(!group.StartsWith("CPU [#",StringComparison.OrdinalIgnoreCase)&&
                   !string.Equals(group,"CPU",StringComparison.OrdinalIgnoreCase))continue;
                packages++;
                double value=BitConverter.ToDouble(b,at+284);
                if(CpuSample.Plausible(value))chip=value;
            }
            if(packages==1&&chip.HasValue){msg.AppendLine("HWiNFO   CPU Package Power");return chip;}
            msg.AppendLine(packages>1?"HWiNFO 封装通道不唯一。":"HWiNFO 未提供有效的 CPU 封装读数。");
            return null;
        }
        public static double? Read(StringBuilder message){
            try{
                using(var file=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read))
                using(var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                    if(view.Capacity<44||view.Capacity>8388608)throw new InvalidDataException();
                    byte[] data=new byte[(int)view.Capacity];
                    // Accept only a stable, current snapshot. No writes to the mapping or the publisher.
                    long start=view.ReadInt64(12);
                    if(view.ReadArray<byte>(0,data,0,data.Length)!=data.Length||start!=view.ReadInt64(12)
                        ||view.ReadUInt32(0)!=BitConverter.ToUInt32(data,0))throw new InvalidDataException();
                    long seconds=(DateTime.UtcNow.Ticks-621355968000000000L)/10000000L;
                    return Parse(data,seconds,message);
                }
            }catch(FileNotFoundException){message.AppendLine("没有可读取的 HWiNFO 共享数据。");}
            catch(UnauthorizedAccessException){message.AppendLine("HWiNFO 共享数据拒绝访问。");}
            catch{message.AppendLine("HWiNFO 本次采样无效。");}
            return null;
        }
    }
}
