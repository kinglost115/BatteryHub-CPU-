using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LaptopPower {
    internal sealed class View : Form {
        public Action OnScreenChange,OnResume;
        public Func<bool,bool> OnSetAuto;
        public Func<string,bool> OnSetInterval;
        readonly bool addon; readonly float scale;
        readonly CheckBox toggle=new CheckBox();
        readonly ComboBox samples=new ComboBox();
        readonly Button close=new Button();
        readonly ToolTip help=new ToolTip();
        bool updating;
        public Reading Reading;
        public CpuSample Sample;
        public string SourceText;
        int interval;
        public MonitorInfo Panel;
        public Trail History;
        public long Now;
        public string Status="获取数据…";
        public bool Auto,Fault;
        static readonly Color ink=Color.FromArgb(21,39,64),muted=Color.FromArgb(81,100,124);
        static readonly Color teal=Color.FromArgb(0,118,103);
        static readonly Color pale=Color.FromArgb(241,246,250),line=Color.FromArgb(221,230,239);
        static readonly Color red=Color.FromArgb(176,61,25);
        int U(int v){return (int)Math.Round(scale*v);}
        public View(bool plugin){
            addon=plugin;Text="CPU 封装功耗与内屏";BackColor=Color.White;DoubleBuffered=true;
            FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=Math.Max(1,g.DpiX/96);
            Font=new Font("Microsoft YaHei UI",9.25f);ForeColor=ink;
            ClientSize=new Size(U(456),U(464));ShowInTaskbar=true;
            if(!addon){
                toggle.SetBounds(U(24),U(364),U(414),U(28));
                toggle.Text="自动切换内屏    拔电 60 Hz   /   插电 120 Hz";
                toggle.FlatStyle=FlatStyle.System;
                help.SetToolTip(toggle,"仅调整内屏本次会话的刷新率。启用或切换电源后等待三秒，切换时可能短暂闪屏。关闭后保留当前模式。");
                toggle.CheckedChanged+=delegate{
                    if(updating)return;
                    if(OnSetAuto!=null&&!OnSetAuto(toggle.Checked)){
                        updating=true;toggle.Checked=!toggle.Checked;updating=false;
                    }
                };
                samples.DropDownStyle=ComboBoxStyle.DropDownList;
                samples.SetBounds(U(101),U(423),U(78),U(28));
                samples.Items.AddRange(new object[]{"2 秒","5 秒","10 秒"});
                samples.SelectedIndexChanged+=delegate{
                    if(!updating&&OnSetInterval!=null&&samples.SelectedIndex>=0)
                        OnSetInterval(new string[]{"2","5","10"}[samples.SelectedIndex]);
                };
                Controls.Add(toggle);Controls.Add(samples);
            }
            var source=new Button();
            source.SetBounds(U(336),U(103),U(96),U(30));
            source.FlatStyle=FlatStyle.Flat;source.FlatAppearance.BorderSize=0;
            source.BackColor=pale;source.ForeColor=ink;source.Text="功率来源";
            source.Click+=delegate{
                using(var info=new Form{Text="功率来源",StartPosition=FormStartPosition.CenterParent,
                    ClientSize=new Size(U(484),U(306)),Font=this.Font,MinimizeBox=false,MaximizeBox=false}){
                    var report=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                        WordWrap=true,Dock=DockStyle.Fill,Text=SourceText??"正在检测…",BackColor=Color.White,
                        ForeColor=ink,BorderStyle=BorderStyle.None};
                    info.BackColor=Color.White;
                    info.Padding=new Padding(U(16));info.Controls.Add(report);
                    info.Shown+=delegate{report.Select(0,0);};
                    info.ShowDialog(this);
                }
            };
            Controls.Add(source);
            var verify=new Button();
            verify.SetBounds(U(202),U(421),U(124),U(31));
            verify.FlatStyle=FlatStyle.Flat;verify.FlatAppearance.BorderSize=0;
            verify.BackColor=pale;verify.ForeColor=ink;verify.Text="检测 60 / 120 Hz";
            help.SetToolTip(verify,"仅做 Windows 模式预检，不应用任何新刷新率。");
            verify.Click+=delegate{
                var d=new Display();var current=d.Inspect();
                if(!current.Ready){MessageBox.Show(this,current.Problem,"内屏模式预检");return;}
                string low=d.TestMode(current,60);
                string high=d.TestMode(current,120);
                string result=low=="OK"&&high=="OK"?"两档预检均通过。未执行切换。":"预检未通过，建议保持自动切换关闭。";
                MessageBox.Show(this,current.Width+" × "+current.Height+"    当前 "+current.Hz+" Hz\r\n\r\n60 Hz    "+low+"\r\n120 Hz    "+high+"\r\n\r\n"+result,"内屏模式预检");
            };
            Controls.Add(verify);
            close.SetBounds(U(336),U(421),U(96),U(31));
            close.FlatStyle=FlatStyle.Flat;close.FlatAppearance.BorderSize=0;
            close.BackColor=ink;close.ForeColor=Color.White;close.Text=addon?"关闭":"收起到托盘";
            close.Click+=delegate{Hide();};Controls.Add(close);
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
            };
        }
        public void UpdateControls(Options prefs){
            updating=true;Auto=prefs.Auto;interval=prefs.Interval;
            if(!addon){
                toggle.Checked=Auto;
                samples.SelectedIndex=prefs.Interval==10?2:(prefs.Interval==5?1:0);
            }
            updating=false;Invalidate();
        }
        protected override void WndProc(ref Message msg) {
            base.WndProc(ref msg);
            if(msg.Msg==0x007e&&OnScreenChange!=null)OnScreenChange();
            if(msg.Msg==0x0218&&(msg.WParam.ToInt32()==18||msg.WParam.ToInt32()==7)&&OnResume!=null)OnResume();
        }
        protected override void Dispose(bool disposing){if(disposing)help.Dispose();base.Dispose(disposing);}
        protected override bool ProcessCmdKey(ref Message m,Keys k){if(k==Keys.Escape){Hide();return true;}return base.ProcessCmdKey(ref m,k);}
        public void Open(){
            if(!Visible)Show();
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Activate();Invalidate();
        }
        void LabelAt(Graphics g,string text,int x,int y,int w,int h,float size,Color color,bool bold=false,bool right=false){
            using(var font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var format=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
                g.DrawString(text,font,brush,new RectangleF(x,y,w,h),format);
        }
        protected override void OnPaint(PaintEventArgs ev){
            base.OnPaint(ev);if(Reading==null||History==null||Sample==null)return;
            var g=ev.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color accent=!Sample.Watts.HasValue?muted:teal;
            LabelAt(g,CpuSample.Label,21,15,295,25,15,ink,true);
            LabelAt(g,Sample.Value,19,37,281,59,37,accent,true);
            LabelAt(g,Reading.LevelText,300,29,133,37,24,ink,true,true);
            LabelAt(g,Reading.Ac==true?"外接电源":Reading.Ac==false?"电池供电":"电源状态未知",270,64,162,23,13,muted,false,true);
            LabelAt(g,Sample.Watts.HasValue?Sample.Source:"等待 CPU 封装读数",21,96,306,20,12,muted);
            LabelAt(g,"采样间隔 "+interval+" 秒    ·    插电和离电均显示 CPU 封装",21,117,313,21,12,muted);
            g.TranslateTransform(0,50);
            using(var b=new SolidBrush(pale))g.FillRectangle(b,0,105,456,156);
            LabelAt(g,"近 5 分钟 · "+CpuSample.Label,21,112,232,25,14,ink,true);
            LabelAt(g,History.Average,225,112,207,25,12,muted,false,true);
            Chart(g);
            LabelAt(g,"笔记本内屏",21,273,150,27,15,ink,true);
            string rate=Panel!=null&&Panel.Hz>0?Panel.Width+" × "+Panel.Height+"    "+Panel.Hz+" Hz":"未识别";
            LabelAt(g,rate,156,273,277,27,15,ink,true,true);
            using(var p=new Pen(line))g.DrawLine(p,24,307,432,307);
            if(addon)LabelAt(g,Auto?"自动切换已开启    拔电 60 Hz   /   插电 120 Hz":"自动切换已关闭",21,313,418,29,14,ink,true);
            LabelAt(g,Status,21,338,415,23,12,Fault?red:muted);
            LabelAt(g,addon?"在 BatteryHub 插件页设置":"采样间隔",21,371,addon?178:78,31,12,muted);

        }
        void Chart(Graphics g){
            const int left=59,right=428,top=151,bottom=227;
            double max=5;bool any=false;
            foreach(Record r in History.Rows)if(r.Draw.HasValue){any=true;max=Math.Max(max,r.Draw.Value);}
            max=5*Math.Ceiling(max/5);
            using(var p=new Pen(line)){for(int i=0;i<3;i++)g.DrawLine(p,left,top+i*38,right,top+i*38);}
            LabelAt(g,max.ToString("0")+" W",4,139,49,22,11,muted,false,true);
            LabelAt(g,"0",5,216,47,22,11,muted,false,true);
            LabelAt(g,"5 分钟前",56,231,97,21,11,muted);
            LabelAt(g,"现在",347,231,84,21,11,muted,false,true);
            if(!any){LabelAt(g,"获取有效读数后显示功耗曲线",135,171,284,33,13,muted);return;}
            PointF? last=null;
            using(var p=new Pen(teal,2.2f){LineJoin=LineJoin.Round})
            using(var brush=new SolidBrush(teal))foreach(Record r in History.Rows){
                if(!r.Draw.HasValue){last=null;continue;}
                var pt=new PointF((float)(right-(Now-r.Time)*(right-left)/300000.0),(float)(bottom-(bottom-top)*r.Draw.Value/max));
                if(last.HasValue)g.DrawLine(p,last.Value,pt);else g.FillEllipse(brush,pt.X-2,pt.Y-2,4,4);
                last=pt;
            }
        }
    }
}
