using System;
namespace LaptopPower {
    // Act once per power/topology change. A manual change made later takes priority.
    internal sealed class Switch {
        readonly IDisplay display; readonly Func<bool?> acNow;
        long refresh,stableAt,verifyAt;
        bool? source;bool handled,enabled;
        MonitorInfo baseline;
        int requested;
        public MonitorInfo Panel {get;private set;}
        public string Status {get;private set;}
        public bool Fault {get;private set;}
        public Switch(IDisplay panel,Func<bool?> read){display=panel;acNow=read;Status="仅监测";}
        public void Invalidate(){refresh=0;}
        public void Reset(){
            source=null;handled=false;refresh=0;baseline=null;verifyAt=0;
        }
        void Fail(string message) {
            Fault=true;Status=message;handled=true;verifyAt=0;
        }
        void Observe(long now) {
            var current=display.Inspect();refresh=now+20000;
            if(Panel==null||!Panel.Same(current)||Panel.Problem!=current.Problem){handled=false;stableAt=now+3000;}
            Panel=current;
        }
        public void Tick(long now,bool auto,bool? ac) {
            if(auto!=enabled) {enabled=auto;Fault=false;Reset();}
            if(verifyAt!=0) {
                if(now<verifyAt)return;
                verifyAt=0;Panel=display.Inspect();refresh=now+20000;
                if(!baseline.Same(Panel)) {Fail("显示配置已变化，已停止切换");return;}
                if(Panel.Hz==requested && Panel.Ready){
                    Status="已切换到 "+requested+" Hz";handled=true;
                }else if(Panel.Hz==baseline.Hz && Panel.Ready){
                    Fail("系统保留了 "+Panel.Hz+" Hz");
                }else {
                    // Never guess which screen to restore, nor try to override a new manual mode.
                    Fail("未能核实新模式，请检查显示设置");return;
                }
            }
            if(ac!=source){source=ac;handled=false;stableAt=now+3000;refresh=0;}
            if(now>=refresh)Observe(now);
            if(!auto){Status="仅监测，不改变系统设置";return;}
            if(Fault)return;
            if(!source.HasValue){Status="等待电源状态稳定";return;}
            if(!Panel.Ready){Status=Panel.Problem;return;}
            int target=source.Value?120:60;
            if(handled){
                if(Panel.Hz!=target)Status="保留手动设置，等待下次插拔";
                return;
            }
            if(Panel.Hz==target){handled=true;Status="当前已是 "+target+" Hz";return;}
            if(now<stableAt){Status="确认供电稳定后切换至 "+target+" Hz";return;}
            var actual=display.Inspect();
            if(!actual.Same(Panel)||!actual.Ready||actual.Hz!=Panel.Hz){
                Panel=actual;stableAt=now+3000;refresh=now+20000;
                Status=actual.Ready?"等待新显示配置稳定":actual.Problem;return;
            }
            if(acNow()!=source){Reset();Status="等待电源状态稳定";return;}
            requested=target;baseline=actual;handled=true;
            string error=display.Apply(actual,requested,delegate{return source.HasValue&&acNow()==source;});
            if(error!=null){Fail(error);return;}
            verifyAt=now+2000;Status="核对内屏刷新率…";
        }
    }
}
