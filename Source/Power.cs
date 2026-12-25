using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace LaptopPower {
    // Supply state and charge percentage are for the screen policy and status only.
    internal sealed class Reading {
        public readonly bool? Ac;
        public readonly int Level;
        public readonly bool Present;
        public string LevelText {get{return Level<0?"—":Level.ToString()+"%";}}
        public Reading(bool? ac,int pct,bool present){
            Present=present;
            Ac=present?ac:null;
            Level=present&&pct>=0&&pct<=100?pct:-1;
        }
    }

    internal static class Battery {
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetSystemPowerStatus([Out]byte[] buffer);
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level,IntPtr input,int size,[Out]byte[] buffer,int output);
        public static Reading Read(){
            byte[] status=new byte[12],data=new byte[32];
            bool ok=GetSystemPowerStatus(status);
            bool valid=CallNtPowerInformation(5,IntPtr.Zero,0,data,data.Length)==0;
            bool? ac=ok&&status[0]<=1?(bool?)(status[0]==1):null;
            bool present=valid?data[1]!=0:(!ok||status[1]==255||(status[1]&128)==0);
            if(valid && (!present || !ac.HasValue || (data[0]!=0)!=ac.Value)) ac=null;
            if(!valid||!present) ac=null;
            return new Reading(ac,ok&&present?status[2]:-1,present);
        }
    }

    internal class Record {
        public long Time; public double? Draw;
        public Record(long time,double? draw) {Time=time; Draw=draw;}
    }
    internal sealed class Trail {
        public readonly List<Record> Rows=new List<Record>();
        public void Add(long now, double? watts) {
            if(Rows.Count>0 && now-Rows[Rows.Count-1].Time>15000) Rows.Add(new Record(now-1,null));
            Rows.Add(new Record(now,watts));
            Rows.RemoveAll(delegate(Record r){return now-r.Time>300000;});
        }
        public string Average {
            get {
                double sum=0; int count=0;
                foreach(Record row in Rows) if(row.Draw.HasValue){sum+=row.Draw.Value; count++;}
                return count==0?"等待有效样本":"平均 "+(sum/count).ToString("0.0",CultureInfo.InvariantCulture)+" W";
            }
        }
    }

    // Remove only this plugin's two retired keys. Keep unrelated BatteryHub preferences.
    internal sealed class Options {
        readonly string path;
        readonly SortedDictionary<string,string> fields=new SortedDictionary<string,string>(StringComparer.Ordinal);
        static bool Retired(string key){
            return string.Equals(key,"ShowHz",StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key,"Key.details",StringComparison.OrdinalIgnoreCase);
        }
        public Options(string file){
            path=file;
            try{
                if(!File.Exists(path)) return;
                var kept=new List<string>();
                bool migrate=false;
                foreach(string line in File.ReadAllLines(path,Encoding.UTF8)){
                    int i=line.IndexOf('=');
                    if(i>0){
                        string key=line.Substring(0,i);
                        if(Retired(key)){migrate=true;continue;}
                        fields[key]=line.Substring(i+1);
                    }
                    kept.Add(line);
                }
                if(migrate)WriteLines(kept);
            } catch {fields.Clear();}
        }
        string Get(string k,string fallback){string result;return fields.TryGetValue(k,out result)?result:fallback;}
        public bool Auto {get{return Get("AutoHz","0")=="1";}}
        public int Interval {get{string v=Get("Interval","2");return v=="5"?5:v=="10"?10:2;}}
        public bool Set(string k,string v) {
            if(string.IsNullOrEmpty(k)||k.Length>512||k.IndexOfAny(new char[]{' ','=','\r','\n','\0'})>=0||
               v.Length>65536||v.IndexOfAny(new char[]{'\r','\n','\0'})>=0) return false;
            if(Retired(k))return true;
            if(k=="AutoHz" && v!="" && v!="0" && v!="1")return false;
            if(k=="Interval" && v!="" && v!="2" && v!="5" && v!="10")return false;
            string old=Get(k,null);if(old==v)return true;
            if(v=="")fields.Remove(k);else fields[k]=v;
            if(WriteLines(PreferenceLines()))return true;
            if(old==null)fields.Remove(k);else fields[k]=old;
            return false;
        }
        IEnumerable<string> PreferenceLines(){
            foreach(var entry in fields)yield return entry.Key+"="+entry.Value;
        }
        bool WriteLines(IEnumerable<string> lines){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllLines(tmp,lines,new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                return true;
            } catch {
                try{File.Delete(tmp);}catch{}
                return false;
            }
        }
    }
}
