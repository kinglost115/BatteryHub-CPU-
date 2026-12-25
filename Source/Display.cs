using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace LaptopPower {
    internal sealed class MonitorInfo {
        public string Name="", Identity="", Problem="", Panel="";
        public int Hz, Width, Height;
        public bool Ready {get{return Identity!="" && Name!="" && Problem=="";}}
        public bool Same(MonitorInfo other) {
            return other!=null && Identity!="" && other.Identity==Identity && Name==other.Name && Width==other.Width && Height==other.Height;
        }
        public static MonitorInfo Block(string reason){return new MonitorInfo{Problem=reason};}
    }
    internal interface IDisplay {
        MonitorInfo Inspect();
        string Apply(MonitorInfo expected,int hz, Func<bool> valid);
    }
    internal sealed class Display : IDisplay {
        const uint ActiveVirtual=0x52; // ONLY_ACTIVE_PATHS | VIRTUAL_MODE_AWARE | VIRTUAL_REFRESH_RATE_AWARE
        const int PathSize=72, ModeSize=64;
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out] byte[] path,ref uint modes,[Out] byte[] mode,IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out]byte[] packet);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern bool EnumDisplaySettingsExW(string device,int number,[In,Out]byte[] devmode,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern int ChangeDisplaySettingsExW(string device,[In,Out]byte[] devmode,IntPtr hwnd,uint flags,IntPtr param);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        static int N(byte[] b,int i){return BitConverter.ToInt32(b,i);}
        static void Put(byte[] b,int i,int v){Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,i,4);}
        static string Device(byte[] paths,int off,bool target) {
            var d=new byte[target?420:84]; Put(d,0,target?2:1);Put(d,4,d.Length);
            Buffer.BlockCopy(paths,off,d,8,12);
            if(DisplayConfigGetDeviceInfo(d)!=0)return "";
            return Encoding.Unicode.GetString(d,target?164:20,target?256:64).Split('\0')[0].Trim().ToUpperInvariant();
        }
        static byte[] Mode(string device,int index) {
            byte[] dm=new byte[220];dm[68]=220;
            return EnumDisplaySettingsExW(device,index,dm,0)?dm:null;
        }
        static bool Compatible(byte[] a,byte[] b) {
            return a!=null && b!=null && N(a,168)==N(b,168) && N(a,172)==N(b,172) && N(a,176)==N(b,176) &&
              N(a,84)==N(b,84) && N(a,180)==N(b,180);
        }
        internal static bool Internal(int t) {return t==int.MinValue||t==6||t==11||t==13;}
        public MonitorInfo Inspect() {
            try {return Scan();} catch {return MonitorInfo.Block("无法读取显示配置");}
        }
        MonitorInfo Scan() {
            if(GetSystemMetrics(0x1000)!=0)return MonitorInfo.Block("远程桌面下暂停");
            uint np,nm;
            if(GetDisplayConfigBufferSizes(ActiveVirtual,out np,out nm)!=0 || np==0 || np>128 || nm==0 || nm>1024)
                return MonitorInfo.Block("系统未提供完整显示信息");
            byte[] p=new byte[np*PathSize], m=new byte[nm*ModeSize];
            if(QueryDisplayConfig(ActiveVirtual,ref np,p,ref nm,m,IntPtr.Zero)!=0)return MonitorInfo.Block("显示配置正在变化");
            var ids=new List<string>(); var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int inner=-1; var info=new MonitorInfo();
            for(int i=0;i<np;i++) {
                int o=PathSize*i;
                string gdi=Device(p,o,false);
                if(!gdi.StartsWith(@"\\.\DISPLAY",StringComparison.Ordinal))return MonitorInfo.Block("无法确认显示来源");
                if(!names.Add(gdi))return MonitorInfo.Block("复制投屏时暂停");
                bool internalPanel=Internal(N(p,o+36));
                string route=BitConverter.ToString(p,o+20,12);
                var current=Mode(gdi,-1);if(current==null)return MonitorInfo.Block("无法核对屏幕模式");
                string id=gdi+"|"+route+"|"+N(current,76)+","+N(current,80)+"|"+N(current,172)+"x"+N(current,176)+"|"+N(current,168)+"|"+N(current,84);
                if(!internalPanel) {ids.Add(id+"@"+N(current,184));continue;}
                if(inner>=0)return MonitorInfo.Block("检测到多个内屏");
                inner=o;
                string panel=Device(p,o+20,true);
                if(!panel.StartsWith(@"\\?\DISPLAY#",StringComparison.Ordinal))return MonitorInfo.Block("无法核对内屏标识");
                var parts=panel.Split('#');
                if(parts.Length<3||parts[1].Length==0)return MonitorInfo.Block("内屏标识不完整");
                ids.Add(id+"|"+panel);
                info.Name=gdi;info.Panel=parts[1];info.Hz=N(current,184);info.Width=N(current,172);info.Height=N(current,176);
            }
            if(inner<0)return MonitorInfo.Block("未启用内屏");
            ids.Sort(StringComparer.Ordinal);
            info.Identity=string.Join(";",ids);
            int flags=N(p,inner+68);
            if((flags&0x10)!=0)info.Problem="动态刷新率下暂停";
            else if(N(p,inner+40)!=1)info.Problem="旋转屏幕时暂停";
            else if(info.Hz!=60&&info.Hz!=120)info.Problem="保留当前自定义刷新率";
            else {
                int idx=(flags&8)!=0?BitConverter.ToUInt16(p,inner+34):N(p,inner+32);
                if(idx<0 || idx>=nm || N(m,idx*ModeSize)!=2)info.Problem="无法确认内屏信号频率";
                else {
                    int n=N(m,idx*ModeSize+32),d=N(m,idx*ModeSize+36);
                    if(d<=0||n<=0||Math.Abs((double)n/d-info.Hz)>0.75)info.Problem="逻辑刷新率与信号不符";
                }
            }
            return info;
        }
        // Enumerate only modes filtered by Windows for this named internal panel.
        string Prepare(MonitorInfo expected,int hz,out byte[] request) {
            request=null;
            if(!expected.Ready||(hz!=60&&hz!=120))return "不支持的模式";
            byte[] now=Mode(expected.Name,-1);
            if(now==null||N(now,172)!=expected.Width||N(now,176)!=expected.Height||N(now,184)!=expected.Hz)return "屏幕模式有变化";
            bool low=false, high=false;
            for(int i=0;i<4096;i++){
                var dm=Mode(expected.Name,i);if(dm==null)break;
                if(!Compatible(dm,now))continue;
                if(N(dm,184)==60)low=true;
                if(N(dm,184)==120)high=true;
                if(low&&high)break;
            }
            if(!low||!high)return "当前分辨率没有匹配的 60 / 120 Hz 模式";
            request=now;Put(request,72,0x400000);Put(request,184,hz);
            return null;
        }
        internal string CheckModes(MonitorInfo expected){byte[] b;return Prepare(expected,60,out b);}
        // Diagnostic path: CDS_TEST only. This method cannot apply a display mode.
        internal string TestMode(MonitorInfo expected,int hz) {
            byte[] req;
            string error=Prepare(expected,hz,out req);if(error!=null)return error;
            var current=Inspect();
            if(!current.Ready||!current.Same(expected)||current.Hz!=expected.Hz)return "显示配置变化";
            int rc=ChangeDisplaySettingsExW(expected.Name,req,IntPtr.Zero,2,IntPtr.Zero);
            int last=Marshal.GetLastWin32Error();
            return rc==0?"OK":"CDS_TEST="+rc+", Win32="+last;
        }
        public string Apply(MonitorInfo expected,int hz,Func<bool> valid) {
            try{
                byte[] req;
                string error=Prepare(expected,hz,out req);if(error!=null)return error;
                var pre=Inspect();
                if(!pre.Ready || !pre.Same(expected) || pre.Hz!=expected.Hz || !valid())return "电源或屏幕发生变化";
                int rc=ChangeDisplaySettingsExW(expected.Name,(byte[])req.Clone(),IntPtr.Zero,2,IntPtr.Zero); // CDS_TEST
                if(rc!=0)return "系统预检未通过 ("+rc+")";
                var last=Inspect();
                if(!last.Ready||!last.Same(expected)||last.Hz!=expected.Hz||!valid())return "切换前环境发生变化";
                // No registry write and no global/default monitor target.
                rc=ChangeDisplaySettingsExW(expected.Name,req,IntPtr.Zero,0,IntPtr.Zero);
                return rc==0?null:"Windows 未应用此模式 ("+rc+")";
            }catch{return "系统拒绝了切换";}
        }
    }
}
