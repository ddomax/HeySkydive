using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using Microsoft.Win32;

// Report observed animated bars or a Listening pill after capture starts.
sealed class ListeningTime {
    public readonly int Route;
    public readonly string Title,Detail,Started;
    public readonly Stopwatch Timer;
    public readonly long OpenMs;
    public string Text {get;private set;}
    public bool Done {get;private set;}
    public bool Slow {get;private set;}
    public bool LevelSeen;
    long firstSeen=-1;
    int seenState;

    public ListeningTime(int route, string title, string detail, Stopwatch timer, long openMs, bool confirmed){
        Route=route;Title=title;Detail=detail;Timer=timer;OpenMs=openMs;
        Started=DateTime.Now.ToString("HH:mm:ss");
        Text="等待音量条或 Listening";
        if(confirmed)Complete(openMs,7);
    }
    void Complete(long elapsed,int state){
        Text=(state==8?"音量条波动 ":"浮球 Listening ")+(elapsed/1000.0).ToString("0.00")+" 秒";
        Done=true;
    }
    public bool Update(int state,bool active,long elapsed){
        if(Done)return false;
        if(!active||((state==2||state==4) && elapsed-OpenMs>800)){
            Done=true;Text="未观察到音量条或 Listening";return true;
        }
        if(state==8){
            Complete(elapsed,8);return true;
        }
        if(state==7){
            if(firstSeen<0||seenState!=state){firstSeen=elapsed;seenState=state;}
            else if(elapsed-firstSeen>=100){
                Complete(firstSeen,7);return true;
            }
        }else firstSeen=-1;
        if(!Slow && elapsed>=4000 && firstSeen<0){
            Slow=true;Text="仍未确认音量条或 Listening";return true;
        }
        return false;
    }
}

class HeySkydive:ApplicationContext {
    const string App="Hey Skydive";
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolStripMenuItem status=new ToolStripMenuItem("启动中…");
    readonly ToolStripMenuItem captureInfo=new ToolStripMenuItem("Skydive · 正在检查");
    readonly ToolStripMenuItem inputInfo=new ToolStripMenuItem("默认输入 · 正在检查");
    readonly ToolStripMenuItem listenerInfo=new ToolStripMenuItem("唤醒器输入 · 正在检查");
    readonly CaptureHealth health=new CaptureHealth();
    readonly ToolStripMenuItem lastWake=new ToolStripMenuItem("最近唤醒 · 暂无");
    readonly ToolStripMenuItem toggle=new ToolStripMenuItem("暂停监听");
    readonly ToolStripMenuItem wake=new ToolStripMenuItem("立即唤醒");
    readonly ToolStripMenuItem sensitivity=new ToolStripMenuItem("识别灵敏度");
    readonly Control ui=new Control();
    readonly AutoResetEvent signal=new AutoResetEvent(false);
    readonly Thread worker;
    readonly Icon idle=MakeIcon(Color.FromArgb(0,137,103)),wait=MakeIcon(Color.FromArgb(54,97,230)),off=MakeIcon(Color.FromArgb(107,114,128)),error=MakeIcon(Color.FromArgb(202,90,14));
    volatile bool paused,locked,exiting,suspended;
    volatile int level=1;
    readonly VisibleModeMenu visibleMode;
    sealed class Trigger {
        public readonly bool Manual;
        public readonly Session.Mode Mode;
        public volatile bool Finished;
        public readonly Stopwatch Timer=Stopwatch.StartNew();
        public Trigger(bool manual,Session.Mode mode){Manual=manual;Mode=mode;}
    }
    Trigger request;
    int frames,failed;
    void RequestWake(bool manual){
        if(Interlocked.CompareExchange(ref request,new Trigger(manual,visibleMode.SelectedMode),null)==null)
            signal.Set();
    }
    string current="";
    static readonly string stateFile=Path.Combine(Root,"status.txt");
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
    static Icon MakeIcon(Color color){
        using(var b=new Bitmap(64,64))using(var g=Graphics.FromImage(b))
        using(var bg=new SolidBrush(color))using(var p=new Pen(Color.White,5)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.FillEllipse(bg,1,1,62,62);
            p.StartCap=p.EndCap=LineCap.Round;
            int[] h={5,12,18,10,5};
            for(int i=0;i<5;i++)g.DrawLine(p,14+9*i,32-h[i],14+9*i,32+h[i]);
            var raw=b.GetHicon();
            using(var icon=Icon.FromHandle(raw)){var copy=(Icon)icon.Clone();DestroyIcon(raw);return copy;}
        }
    }
    void Set(string text,Icon icon,bool alert=false){
        if(current==text||exiting)return;current=text;
        try{File.WriteAllText(stateFile,DateTime.Now.ToString("s")+"  "+text+Environment.NewLine,new System.Text.UTF8Encoding(false));}catch(IOException){}catch(UnauthorizedAccessException){}
        if(exiting)return;
        try{ui.BeginInvoke((Action)delegate{
            if(exiting)return;
            tray.Icon=icon;tray.Text=App+"  ·  "+text;
            status.Text=text;wake.Enabled=!paused && icon!=wait;
            if(alert)tray.ShowBalloonTip(2600,App,text,icon==error?ToolTipIcon.Warning:ToolTipIcon.Info);
        });}catch(InvalidOperationException){}
    }
    static readonly string sensitivityFile=Path.Combine(Root,"wake-sensitivity.txt");
    static readonly string[] sensitivityKeys={"low","standard","high"};
    static readonly string[] sensitivityNames={"低","标准","高"};
    static int SavedSensitivity(){
        try{
            string saved=File.ReadAllText(sensitivityFile,System.Text.Encoding.UTF8).Trim();
            if(saved=="remote")return 2;
            int index=Array.IndexOf(sensitivityKeys,saved);
            return index<0?1:index;
        }catch(IOException){return 1;}catch(UnauthorizedAccessException){return 1;}
    }
    void Choose(int i,bool save){
        level=i;
        for(int n=0;n<sensitivityKeys.Length;n++)((ToolStripMenuItem)sensitivity.DropDownItems[n]).Checked=n==i;
        if(save){
            try{File.WriteAllText(sensitivityFile,sensitivityKeys[i],new System.Text.UTF8Encoding(false));}
            catch(IOException){Record("灵敏度本次生效，保存失败");}
            catch(UnauthorizedAccessException){Record("灵敏度本次生效，目录不可写");}
        }
        Record("本地识别灵敏度 · "+sensitivityKeys[i]);
        signal.Set();
    }
    void Toggle(){
        paused=!paused;toggle.Text=paused?"恢复监听":"暂停监听";
        if(paused)Interlocked.Exchange(ref request,null);
        signal.Set();
    }
    HeySkydive(){
        ui.CreateControl();
        view=shared.CreateViewAccessor(0,4);Record("唤醒器启动");
        var heading=menu.Items.Add("嘿，Skydive");
        heading.Font=new Font(menu.Font,FontStyle.Bold);
        status.Enabled=false;menu.Items.Add(status);
        captureInfo.Enabled=false;inputInfo.Enabled=false;
        menu.Items.Add(captureInfo);menu.Items.Add(inputInfo);
        listenerInfo.Enabled=false;menu.Items.Add(listenerInfo);
        menu.Opening+=delegate{UpdateInput(true);};
        var ticker=new System.Windows.Forms.Timer{Interval=1600};
        ticker.Tick+=delegate{if(!locked&&!suspended&&!paused)UpdateInput(menu.Visible);};
        ticker.Start();
        lastWake.Enabled=false;menu.Items.Add(lastWake);
        menu.Items.Add(new ToolStripSeparator());
        wake.Click+=delegate{if(!paused)RequestWake(true);};
        menu.Items.Add(wake);
        visibleMode=new VisibleModeMenu(Root,delegate(string warning){
            tray.ShowBalloonTip(3000,App,warning,ToolTipIcon.Warning);
        });
        menu.Items.Add(visibleMode);
        toggle.Click+=delegate{Toggle();};menu.Items.Add(toggle);
        menu.Items.Add("重新连接唤醒器麦克风",null,delegate{ReopenInput("手动重新连接");});
        foreach(string s in sensitivityNames){
            int index=sensitivity.DropDownItems.Count;
            sensitivity.DropDownItems.Add(s,null,delegate{Choose(index,true);});
        }
        menu.Items.Add(sensitivity);Choose(SavedSensitivity(),false);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出唤醒器",null,delegate{ExitThread();});
        tray.ContextMenuStrip=menu;tray.Text=App;tray.Icon=off;tray.Visible=true;
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)menu.Show(Cursor.Position);};
        SystemEvents.SessionSwitch+=OnSwitch;SystemEvents.PowerModeChanged+=OnPower;
        worker=new Thread(Loop){IsBackground=true,Name="Local keyword detection"};worker.Start();
    }
    void OnSwitch(object sender,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.SessionUnlock)
            locked=e.Reason==SessionSwitchReason.SessionLock;
        if(e.Reason==SessionSwitchReason.SessionUnlock)ReopenInput("解锁后重新连接");
        signal.Set();
    }
    void OnPower(object sender,PowerModeChangedEventArgs e){
        if(e.Mode==PowerModes.Suspend||e.Mode==PowerModes.Resume)suspended=e.Mode==PowerModes.Suspend;
        if(e.Mode==PowerModes.Resume)ReopenInput("电脑恢复后重新连接");
        signal.Set();
    }
    protected override void ExitThreadCore(){
        exiting=true;stopWatch.Set();signal.Set();
        SystemEvents.SessionSwitch-=OnSwitch;SystemEvents.PowerModeChanged-=OnPower;
        tray.Visible=false;tray.Dispose();worker.Join(1400);ui.Dispose();
        try{File.WriteAllText(stateFile,"已退出",new System.Text.UTF8Encoding(false));}catch{}
        base.ExitThreadCore();
    }
    int Launch(Trigger t){
        string arg=t.Mode==Session.Mode.Mouse?Session.MouseArgument:t.Mode==Session.Mode.Direct?Session.DirectArgument:"";
        try{
            var cfg=new ProcessStartInfo(Path.Combine(Root,"Wake.exe"),arg){
                WorkingDirectory=Root,UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            using(var p=Process.Start(cfg)){
                bool warned=false;
                while(!p.WaitForExit(150)){
                    if(!warned && t.Timer.ElapsedMilliseconds>=3500 && !Session.Active){
                        warned=true;Record("尚未检测到采集 · "+t.Timer.ElapsedMilliseconds+" ms");
                        Set("Skydive 正在启动语音…",wait);
                    }
                    if(t.Timer.ElapsedMilliseconds>28500)return 4;
                }
                return p.ExitCode;
            }
        }catch(System.ComponentModel.Win32Exception){return 6;}
    }
    static bool Valid(string s){
        return s=="hey1"||s=="hey2"||s=="hei1"||s=="hei2";
    }
    static Detector Create(int l){
        if(l==2)return new Detector(2.0f,0.06f,12);
        return new Detector(1.5f,l==0?0.34f:0.20f);
    }
    static float[] ConvertSamples(byte[] data,int length){
        float[] audio=new float[length/2];
        for(int i=0;i<audio.Length;i++)audio[i]=BitConverter.ToInt16(data,i*2)/32768f;
        return audio;
    }
    bool Enabled {get{return !(paused||locked||exiting||suspended)&&Session.Unlocked;}}
    static readonly int owner=Process.GetCurrentProcess().Id;
    readonly EventWaitHandle muted=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\HeySkydive.Muted."+owner);
    readonly EventWaitHandle stopWatch=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\HeySkydive.EndWatch."+owner);
    readonly MemoryMappedFile shared=MemoryMappedFile.CreateNew(@"Local\HeySkydive.State."+owner,4);
    MemoryMappedViewAccessor view;
    int lastState;
    bool hadCapture;
    readonly Queue<string> history=new Queue<string>();
    static readonly string[] labels={"未知","麦克风已开","静音","正在连接","语音待机","浮窗收起","未显示麦克风","浮球 Listening","长条音量条波动"};
    int deviceGeneration;
    void ReopenInput(string reason){
        Interlocked.Increment(ref deviceGeneration);
        Record("本地监听 · "+reason);
        signal.Set();
    }
    string lastDevice,lastVolume,lastCapture;
    // Read Windows audio controls only. Never set volume or mute, and never read PCM here.
    void UpdateInput(bool details){
        if(exiting)return;
        if(details)listenerInfo.Text=health.Describe();
        try{
            using(var e=new MMDeviceEnumerator()){
                using(var d=e.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia)){
                    var id=d.ID;
                    if(id!=lastDevice){
                        if(lastDevice!=null){
                            Record("Windows · 默认输入已更换");
                            ReopenInput("默认设备切换");
                        }
                        lastDevice=id;
                    }
                    var v=d.AudioEndpointVolume;
                    string flags=v.Mute?"静音":v.MasterVolumeLevelScalar<=0?"音量为零":"未静音";
                    if(flags!=lastVolume){
                        Record("Windows · 默认输入报告"+flags);lastVolume=flags;
                    }
                    if(details)inputInfo.Text="默认输入 · "+d.FriendlyName.Replace("&","&&")+" · "+flags+" "+Math.Round(v.MasterVolumeLevelScalar*100)+"%";
                    try{
                        if(health.Poll(d.AudioMeterInformation.MasterPeakValue))
                            ReopenInput("默认设备有信号，识别器连续收到近零样本");
                    }catch(COMException){}
                    if(details)listenerInfo.Text=health.Describe();
                }
                if(!details && !Session.Active){
                    if(lastCapture!="无采集"){lastCapture="无采集";Record("Skydive 音频会话 · 无采集");}
                    return;
                }
                string label="未检测到采集",state="无采集";
                if(Session.Active){
                    var ps=Process.GetProcessesByName("Skydive");
                    int target=ps.Length==1?ps[0].Id:0;
                    foreach(var p in ps)p.Dispose();
                    if(target==0)state=label="状态未知";
                    else foreach(var d in e.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
                        using(d){
                            var sessions=d.AudioSessionManager.Sessions;
                            for(int i=0;i<sessions.Count;i++){
                                using(var a=sessions[i]){
                                    if(a.GetProcessID!=target || (int)a.State!=1)continue;
                                    label="正在采集 · "+d.FriendlyName.Replace("&","&&");
                                    state=d.ID==lastDevice?"使用默认输入":"使用其他输入";
                                    // Sample only the OS-provided Skydive session meter.
                                    // Store a single threshold crossing, never samples or levels.
                                    var timing=pending;
                                    if(timing!=null && timing.Route==Session.DirectOpened &&
                                        !timing.LevelSeen && timing.Timer.ElapsedMilliseconds<60000){
                                        try{
                                            if(a.AudioMeterInformation.MasterPeakValue>0.02f && pending==timing){
                                                timing.LevelSeen=true;
                                                Record("等待音量条或 Listening 时检测到 Skydive 输入电平变化 · "+timing.Timer.ElapsedMilliseconds+" ms");
                                            }
                                        }catch(Exception){}
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }
                if(state!=lastCapture){Record("Skydive 音频会话 · "+state);lastCapture=state;}
                if(details)captureInfo.Text="Skydive · "+label;
            }
        }catch(Exception){
            if(details){captureInfo.Text="Skydive · 暂时无法查询设备";inputInfo.Text="Windows · 输入状态未知";}
        }
    }
    void Record(string message){
        lock(history){
        history.Enqueue(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+"  "+message);
        while(history.Count>100)history.Dequeue();
        try{File.WriteAllLines(Path.Combine(Root,"voice-events.txt"),history,new System.Text.UTF8Encoding(false));}
        catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    volatile ListeningTime pending;
    void Observe(){
        int n=view.ReadInt32(0);
        if(n!=lastState && n>0 && n<labels.Length){
            lastState=n;Record("Skydive 控件 · "+labels[n]);
        }
    }
    Process observer;
    bool blocked;
    bool ListeningElsewhere(){
        if(!Session.Active){
            if(hadCapture){Observe();Record("Windows · 应用释放麦克风");hadCapture=false;}
            TrackListening(false);
            blocked=false;lastState=0;
            if(observer!=null)stopWatch.Set();
            return false;
        }
        if(!hadCapture){hadCapture=true;Record("Windows · 应用占用麦克风");}
        if(observer!=null && observer.HasExited){
            if(observer.ExitCode!=0)blocked=true;
            observer.Dispose();observer=null;muted.Reset();
        }
        if(observer==null && !blocked && Enabled){
            stopWatch.Reset();muted.Reset();view.Write(0,0);lastState=0;
            var cfg=new ProcessStartInfo(Path.Combine(Root,"Wake.exe"),"--watch "+owner){
                WorkingDirectory=Root,UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            try{observer=Process.Start(cfg);}
            catch(System.ComponentModel.Win32Exception){blocked=true;}
        }
        Observe();TrackListening(true);return !muted.WaitOne(0);
    }
    static void ReleaseMic(WaveInEvent mic){
        try{mic.StopRecording();}catch(Exception){}
        try{mic.Dispose();}catch(Exception){}
    }
    // No PCM is processed after a trigger. For direct activation, keep the
    // device open until Windows reports capture, bounded by the helper timeout.
    internal static string EndHandoff(Session.Mode mode,long elapsed,bool enabled,bool finished,bool capture){
        if(!enabled)return "已暂停或输入设备变更";
        if(capture)return "检测到应用采集";
        if(finished)return "唤醒请求已结束";
        if(elapsed>=(mode==Session.Mode.Direct?13500:3000))return "达到交接时限";
        return null;
    }
    void Handoff(WaveInEvent mic,Trigger t,int generation){
        string reason="状态查询失败";
        try{
            for(;;){
                string end=EndHandoff(t.Mode,t.Timer.ElapsedMilliseconds,
                    Enabled && generation==Volatile.Read(ref deviceGeneration),t.Finished,Session.Active);
                if(end!=null){reason=end;break;}
                Thread.Sleep(35);
            }
        }catch(Exception){reason="状态查询失败";}
        finally{
            ReleaseMic(mic);
            if(!exiting)Record("本地输入释放 · "+reason+" · "+t.Timer.ElapsedMilliseconds+" ms");
        }
    }
    bool Listen(Detector detector,int configured){
        int lastFrame=0;frames=0;failed=0;
        int generation=Volatile.Read(ref deviceGeneration);
        bool live=false,wasMuted=false;
        var sync=new object();
        detector.Reset();
        var mic=new WaveInEvent();
        Trigger handoff=null;
        try{
            mic.DeviceNumber=-1;
            mic.WaveFormat=new WaveFormat(16000,16,1);
            mic.BufferMilliseconds=80;mic.NumberOfBuffers=5;
            bool running=true;
            mic.RecordingStopped+=delegate{lock(sync){if(running){Interlocked.Exchange(ref failed,1);signal.Set();}}};
            mic.DataAvailable+=delegate(object sender,WaveInEventArgs e){
                lock(sync){
                    if(!running||paused||exiting||locked||suspended||Volatile.Read(ref request)!=null)return;
                    try{
                        if(e.BytesRecorded<2)return;
                        var samples=ConvertSamples(e.Buffer,e.BytesRecorded);
                        float peak=0;
                        foreach(float sample in samples)peak=Math.Max(peak,Math.Abs(sample));
                        string word=detector.Feed(samples,peak);
                        health.OnDecodedFrame(peak);
                        Interlocked.Increment(ref frames);
                        if(Valid(word))RequestWake(false);
                    }catch{Interlocked.Exchange(ref failed,1);signal.Set();}
                }
            };
            try{
                health.Begin();
                mic.StartRecording();
                while(Enabled && generation==Volatile.Read(ref deviceGeneration) && configured==level && !ListeningElsewhere()){
                    var wakeRequest=Volatile.Read(ref request);
                    if(wakeRequest!=null){
                        if(wakeRequest.Mode==Session.Mode.Mouse || wakeRequest.Mode==Session.Mode.Direct)handoff=wakeRequest;
                        return true;
                    }
                    if(Volatile.Read(ref failed)!=0 || health.Stalled){
                        Record("本地监听 · "+(health.Stalled?"音频帧中断":"采集或解码异常")+"，重新连接");
                        throw new InvalidOperationException();
                    }
                    if(Volatile.Read(ref frames)!=lastFrame){
                        if(!live)Record("本地监听 · 已收到并处理音频帧");
                        bool isMuted=muted.WaitOne(0);if(!live || isMuted!=wasMuted)Set(isMuted?"已静音，等待「嘿，Skydive」":"等待「嘿，Skydive」",idle);
                        live=true;wasMuted=isMuted;lastFrame=Volatile.Read(ref frames);
                    }
                    signal.WaitOne(550);
                }
                Interlocked.Exchange(ref request,null);return false;
            }finally{lock(sync){running=false;}health.End();}
        }finally{
            if(handoff==null || !ThreadPool.QueueUserWorkItem(delegate(object unused){Handoff(mic,handoff,generation);}))
                ReleaseMic(mic);
        }
    }
    void TrackListening(bool active){
        var item=pending;
        if(item==null)return;
        long ms=item.Timer.ElapsedMilliseconds;
        if(item.Update(lastState,active,ms)){
            Publish(item);
            if(!item.Done && item.Slow && !exiting){
                ui.BeginInvoke((Action)delegate{
                    if(!exiting && !item.Done)tray.ShowBalloonTip(3500,App,
                        "麦克风已开，尚未确认长条音量条波动或浮球 Listening。"+(item.Route==Session.DirectOpened?"保留当前连接。":"请查看 Skydive 状态。"),ToolTipIcon.Info);
                });
            }
        }
        if(item.Done)pending=null;
    }
    void Publish(ListeningTime item){
        string timing="开麦 "+(item.OpenMs/1000.0).ToString("0.00")+" 秒 · "+item.Text;
        string line=item.Started+"  "+item.Title+" · "+timing;
        string detail=item.Detail.Trim();
        Record(item.Title+" · "+timing);
        try{File.WriteAllText(Path.Combine(Root,"last-wake.txt"),line+"\r\n"+detail,new System.Text.UTF8Encoding(false));}
        catch(IOException){}catch(UnauthorizedAccessException){}
        if(exiting)return;
        ui.BeginInvoke((Action)delegate{
            lastWake.Text="最近唤醒 · "+line;
            lastWake.ToolTipText=detail;
            visibleMode.ShowTime(item.Route,timing,detail);
        });
    }
    void Report(int result,long elapsed,string detail,Stopwatch timer,long openMs,bool pill){
        string summary;
        switch(result){
            case 0: summary="麦克风入口"; break;
            case Session.MouseOpened: summary="模拟手点麦克风";break;
            case Session.MouseBusy: summary="鼠标忙或按钮不明确，已跳过";break;
            case Session.DirectOpened: summary="直接开麦";break;
            case Session.Reopened: summary="先收起再打开";break;
            case 12: summary="任务栏入口";break;
            case 13: case 14: summary="任务栏入口";break;
            case 11: summary="已恢复原会话麦克风";break;
            case 2: summary="已有会话或系统暂不可用";break;
            case 3: summary="未找到可用的麦克风按钮";break;
            case 4: summary="超时，未确认开麦";break;
            case 6: summary="未获运行许可";break;
            case 8: summary="麦克风已静音";break;
            case 9: summary="语音连接中断";break;
            default:summary="唤醒组件异常";break;
        }
        Record("唤醒组件退出 · "+summary+" · "+elapsed+" ms");
        pending=null;
        if(Session.Success(result)){
            var item=new ListeningTime(result,summary,detail,timer,openMs,pill);
            if(!item.Done)pending=item;
            Publish(item);
            Set(pill?"Skydive · Listening":"已开麦，等待音量条或 Listening",wait);
            return;
        }
        string line=DateTime.Now.ToString("HH:mm:ss")+"  "+summary+"  "+(elapsed/1000.0).ToString("0.00")+" 秒";
        try{File.WriteAllText(Path.Combine(Root,"last-wake.txt"),line+detail,new System.Text.UTF8Encoding(false));}catch(IOException){}catch(UnauthorizedAccessException){}
        if(exiting)return;
        ui.BeginInvoke((Action)delegate{lastWake.Text="最近唤醒 · "+line;lastWake.ToolTipText=detail.Trim();});
        Set(summary,error,true);
    }
    void Loop(){
        Detector detector=null;int configured=-1;
        try{
            while(!exiting){
                try{
                    if(!Enabled||ListeningElsewhere()){
                        Interlocked.Exchange(ref request,null);
                        if(!Enabled){stopWatch.Set();Set(paused?"已暂停":"系统暂停中",off);}
                        else if(pending!=null)Set(pending.Slow?"已开麦，仍未确认音量条或 Listening":"已开麦，等待音量条或 Listening",wait);
                        else Set(lastState==8?"Skydive · 音量条波动":lastState==7?"Skydive · Listening":lastState==3?"Skydive · Connecting":lastState==5?"浮窗收起，应用仍在用麦":lastState==1?"Skydive 麦克风已开":"语音使用中，已暂停检测",wait);
                        signal.WaitOne(155);continue;
                    }
                    if(configured!=level||detector==null){
                        if(detector!=null){detector.Dispose();detector=null;}
                        configured=level;detector=Create(configured);
                    }
                    if(Volatile.Read(ref request)==null&&!Listen(detector,configured))continue;
                    var from=Interlocked.Exchange(ref request,null);
                    if(from==null)continue;
                    if(!Enabled||ListeningElsewhere()){from.Finished=true;continue;}
                    Record((from.Manual?"托盘手动唤醒":"唤醒词命中")+" · "+from.Mode);
                    Set("正在打开 Skydive 麦克风…",wait);
                    // Ignore a previous session's final observer sample while the new request starts.
                    lastState=0;view.Write(0,0);
                    int result;
                    try{result=Launch(from);}finally{from.Finished=true;}
                    long elapsed=from.Timer.ElapsedMilliseconds;
                    long openMs=elapsed;
                    bool pill=false;
                    string detail="";
                    if((result&0xF0000000)==0x10000000){
                        int connect=((result>>8)&4095)*10;
                        int finish=((result>>20)&255)*10;
                        long before=Math.Max(0,elapsed-connect-finish);
                        detail=String.Format("\r\n请求前约 {0:F2} 秒，开麦请求至检测到采集约 {1:F2} 秒，复核约 {2:F2} 秒",before/1000.0,connect/1000.0,finish/1000.0);
                        openMs=Math.Max(0,elapsed-finish);
                        pill=(result&Session.PillConfirmed)!=0;
                        result&=63;
                    }
                    if(detail.Length>0)Record(detail.Trim());
                    Report(result,elapsed,detail,from.Timer,openMs,pill);
                    signal.WaitOne(Session.Success(result)?180:1700);
                }catch(Exception ex){
                    Set(detector==null?"模型加载失败":"麦克风不可用，正在重试",error,true);
                    Debug.WriteLine(ex);signal.WaitOne(4000);
                }
            }
        }finally{if(detector!=null)detector.Dispose();}
    }
    [STAThread] static int Main(string[] args){
        Directory.SetCurrentDirectory(Root);
        using(var mutex=new Mutex(true,@"Local\HeySkydive.Listener.v1",out created)){
            if(!created)return 1;
            if(args.Length!=0)return 1;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new HeySkydive());
            GC.KeepAlive(mutex);
        }
        return 0;
    }
    static bool created;
}
