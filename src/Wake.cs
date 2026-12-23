using System;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Threading;
using System.IO;
using System.IO.MemoryMappedFiles;

class Wake {
    const string AppId="OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h,ref int n,StringBuilder id);
    static int Find(){
        int sid=Process.GetCurrentProcess().SessionId;
        foreach(var p in Process.GetProcessesByName("Skydive")){
            using(p){try{
                if(p.SessionId!=sid)continue;
                int n=512;var id=new StringBuilder(n);
                if(GetApplicationUserModelId(p.Handle,ref n,id)==0 && id.ToString()==AppId)return p.Id;
            }catch(InvalidOperationException){}}
        }
        return 0;
    }
    sealed class View {
        public InvokePattern mic,unmute,expand;
        public AutomationElement micElement;
        public bool StillReady(bool resume){
            if(micElement==null)return false;
            var c=micElement.Current;
            if(!c.IsEnabled||c.IsOffscreen||c.AutomationId!="Mic")return false;
            var name=c.Name??"";
            return resume?name.StartsWith("Unmute microphone"):name.StartsWith("Speak to Skydive")||name=="Start Voice";
        }
        public bool connecting,live,collapsed,muted,running,other,pillListening;
        public int count;
        public bool Ready {get{return count==1 && mic!=null && !connecting && !muted && !live && !other;}}
        public bool Resume {get{return count==1 && muted && unmute!=null && !live && !connecting && !other;}}
        public bool Audio {get{return live || (collapsed && running && !muted && !connecting && mic==null);}}
    }

    // UIA may briefly expose elements from both the old and new floating windows.
    // Only the explicit Unmute action may resume a session. Never toggle live audio.
    static View Read(int pid){
        var s=new View();
        var cache=new CacheRequest();
        cache.Add(AutomationElement.ProcessIdProperty);
        cache.Add(AutomationElement.IsEnabledProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        cache.Add(AutomationElement.NameProperty);
        using(cache.Activate()){
        var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ProcessIdProperty,pid));
        foreach(AutomationElement w in windows){
            if(w.Cached.IsOffscreen)continue;
            var buttons=w.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
            foreach(AutomationElement b in buttons){
                var c=b.Cached;
                if(c.ProcessId!=pid || c.IsOffscreen)continue;
                string name=c.Name??"";
                object pattern;
                if(c.AutomationId=="Mic"){
                    s.count++;s.micElement=b;
                    if(name.StartsWith("Speak to Skydive")||name=="Start Voice"){
                        if(c.IsEnabled && b.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))
                            s.mic=(InvokePattern)pattern;
                    }else if(name.StartsWith("Cancel voice"))s.connecting=true;
                    else if(name.StartsWith("Mute microphone"))s.live=true;
                    else if(name.StartsWith("Unmute microphone")){
                        s.muted=true;
                        if(c.IsEnabled && b.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))s.unmute=(InvokePattern)pattern;
                    }
                    else s.other=true;
                }else if(c.AutomationId=="Stop" && name.StartsWith("Stop Skydive")){
                    s.running=true;
                }else if((c.AutomationId=="Orb"||c.AutomationId=="Expand")&&name.StartsWith("Expand voice input")){
                    s.collapsed=true;
                    if(c.AutomationId=="Orb" && c.IsEnabled && b.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))s.expand=(InvokePattern)pattern;
                }
            }
            if(s.collapsed){
                foreach(AutomationElement txt in w.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))){
                    if(txt.Cached.IsOffscreen)continue;
                    string label=txt.Cached.Name??"";
                    if(label.StartsWith("Connecting",StringComparison.OrdinalIgnoreCase))s.connecting=true;
                    if(label.Equals("Listening",StringComparison.OrdinalIgnoreCase))s.pillListening=true;
                }
            }
        }
        }
        return s;
    }
    static View TryRead(int pid){
        try{return Read(pid);}
        catch(ElementNotAvailableException){return null;}
        catch(InvalidOperationException){return null;}
        catch(COMException){return null;}
    }
    static void Show(){
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\"+AppId){UseShellExecute=false});
    }
    // This mode only observes the microphone state. A Windows capture session can
    // outlive voice input. The event is a hint; the action path always rechecks UIA.
    static int Watch(int parent){
        using(var owner=Process.GetProcessById(parent))
        using(var shared=MemoryMappedFile.OpenExisting(@"Local\HeySkydive.State."+parent,MemoryMappedFileRights.ReadWrite))
        using(var view=shared.CreateViewAccessor(0,4))
        using(var muted=EventWaitHandle.OpenExisting(@"Local\HeySkydive.Muted."+parent))
        using(var stop=EventWaitHandle.OpenExisting(@"Local\HeySkydive.EndWatch."+parent)){
            try{
                int id=Find();if(id==0)return 2;
                bool last=false;
                while(!owner.HasExited && Session.Unlocked && Session.Active && Find()==id){
                    var s=TryRead(id);
                    if(s!=null){
                        // Only publish a state code, never any screen or voice content.
                        view.Write(0,s.muted?2:s.connecting?3:s.pillListening?7:s.live?1:s.Ready?4:s.collapsed?5:6);
                        if(s.Resume || s.Ready)last=true;
                        else if(s.live || s.connecting || !s.collapsed)last=false;
                        if(last)muted.Set();else muted.Reset();
                    }
                    if(stop.WaitOne(250))break;
                }
            }finally{muted.Reset();}
            return 0;
        }
    }
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor fn,IntPtr param);
    delegate bool WindowVisitor(IntPtr window,IntPtr param);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr window,uint msg,IntPtr command,IntPtr param);
    // The dedicated taskbar window is minimized even when the separate composer is visible.
    // The same WM_SYSCOMMAND/SC_RESTORE as the shell toggles the idle composer or starts voice.
    static IntPtr TaskHost(int id,out bool composer){
        bool visible=false;int found=0;IntPtr result=IntPtr.Zero;
        EnumWindows(delegate(IntPtr w,IntPtr unused){
            int pid;GetWindowThreadProcessId(w,out pid);
            if(pid!=id || !IsWindowVisible(w))return true;
            var name=new StringBuilder(128);GetClassName(w,name,128);
            if(name.ToString().StartsWith("OpenAI.Skydive.Taskbar.",StringComparison.Ordinal)&&IsIconic(w)){found++;result=w;}
            if(name.ToString()=="WinUIDesktopWin32WindowClass" && !IsIconic(w))visible=true;
            return true;
        },IntPtr.Zero);
        composer=visible;
        return found==1?result:IntPtr.Zero;
    }
    static bool TaskActivate(int id,IntPtr host,bool composer){
        bool visible;
        if(host==IntPtr.Zero || !Session.Unlocked || Find()!=id || Session.Active)return false;
        if(TaskHost(id,out visible)!=host || visible!=composer)return false;
        return PostMessage(host,0x0112,new IntPtr(0xF120),IntPtr.Zero);
    }
    static bool Blank(View s){
        if(!s.Ready || !s.StillReady(false))return false;
        try{
            var root=TreeWalker.ControlViewWalker.GetParent(s.micElement);
            while(root!=null && root.Current.ProcessId==s.micElement.Current.ProcessId){
                var next=TreeWalker.ControlViewWalker.GetParent(root);
                if(next==null||next.Current.ProcessId!=root.Current.ProcessId)break;
                root=next;
            }
            if(root==null)return false;
            var draft=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"SavedDraft"));
            if(draft!=null && !draft.Current.IsOffscreen)return false;
            foreach(AutomationElement edit in root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit))){
                object value;
                if(!edit.TryGetCurrentPattern(ValuePattern.Pattern,out value)||!String.IsNullOrEmpty(((ValuePattern)value).Current.Value))return false;
            }
            return true;
        }catch(Exception){return false;}
    }
    // Never issue another taskbar command until the idle input has actually disappeared.
    static bool WaitHidden(int id,IntPtr host){
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<1700){
            bool visible;
            if(Session.Active || !Session.Unlocked)return false;
            if(TaskHost(id,out visible)==host&&!visible){
                // Overlap accessibility verification with the existing stability window.
                long since=timer.ElapsedMilliseconds;
                var s=TryRead(id);
                if(s!=null && !s.running && !s.live && !s.muted && !s.connecting && !s.collapsed && s.count==0){
                    int remaining=65-(int)(timer.ElapsedMilliseconds-since);
                    if(remaining>0)Thread.Sleep(remaining);
                    if(TaskHost(id,out visible)==host && !visible && !Session.Active)return true;
                }
            }
            Thread.Sleep(25);
        }
        return false;
    }
    static int Run(bool directVisible){
        int visibleResult=0;
        var clock=Stopwatch.StartNew();
        bool sawConnecting=false,viaTaskbar=false,shown=false,expanded=false,engaged=false,resume=false;
        int selected=0,attempts=0,success=0;
        long lastAction=-1,firstAction=-1;
        int firstConfirmation=0;
        bool firstPill=false;
        if(!Session.Unlocked)return 2;
        {
            while(clock.ElapsedMilliseconds<23500){
                if(!Session.Unlocked)return 2;
                int id=Find();
                if(attempts>0 && id!=selected)return 5;
                var s=id==0?new View():TryRead(id);
                long now=clock.ElapsedMilliseconds;
                bool capture=Session.Active;
                if(s==null){Thread.Sleep(45);continue;}
                if(attempts>0){
                    if(s.connecting)sawConnecting=true;
                    if(capture && s.Audio && !s.muted && !s.connecting){
                        if(success==0){
                            firstConfirmation=(int)clock.ElapsedMilliseconds;
                            firstPill=s.pillListening;
                        }
                        if(++success>=2){
                            int code=visibleResult!=0?visibleResult:resume?11:viaTaskbar?(s.pillListening?(sawConnecting?13:14):12):0;
                            // A microphone icon or the initial pre-connection pill is not readiness.
                            if(firstPill && s.pillListening)code|=Session.PillConfirmed;
                            // Child-to-tray timing in 10 ms units. The low byte is the result.
                            int connect=(int)Math.Min(4095,(firstConfirmation-firstAction+5)/10);
                            int finish=(int)Math.Min(255,(clock.ElapsedMilliseconds-firstConfirmation+5)/10);
                            return 0x10000000 | (finish<<20) | (connect<<8) | code;
                        }
                    }else success=0;
                    if(s.live||s.connecting||(!resume&&capture))engaged=true;
                    if(now-firstAction>12500)return 4;
                    // A single wake may only press Mic once. After that, observe only.
                    if(engaged && s.Ready && !capture && now-lastAction>2200)return 9;
                    if(engaged && s.muted && now-lastAction>1500)return 8;
                    Thread.Sleep(success>0?45:now-firstAction<2400?80:180);continue;
                }else{
                    visibleResult=0;
                    if(now>9500)return s.running||s.collapsed?2:3;
                    if(s.live||s.connecting)return 2;
                    if(!expanded && !shown && id!=0 && !capture && !s.running && !s.collapsed && !s.muted && !s.other){
                        if(directVisible && s.Ready){
                            // Continue to the same verified Mic invocation used by the fallback.
                            visibleResult=Session.DirectOpened;
                        }else{
                            bool visible;IntPtr host=TaskHost(id,out visible);
                            if(host!=IntPtr.Zero && (visible ? (s.Ready && Blank(s)) : s.count==0)){
                                if(visible){
                                    if(!TaskActivate(id,host,true))return 2;
                                    if(!WaitHidden(id,host))return 2;
                                    visibleResult=Session.Reopened;
                                }
                                selected=id;
                                firstAction=lastAction=clock.ElapsedMilliseconds;
                                if(!TaskActivate(id,host,false))return 2;
                                attempts=1;viaTaskbar=true;
                                Thread.Sleep(55);continue;
                            }
                        }
                    }
                    if(!shown && !capture && !s.running && !s.collapsed && s.count==0){
                        Show();shown=true;
                    }
                    if(!expanded && !shown && s.count==0 && s.collapsed && s.expand!=null && now>=550){
                        expanded=true;
                        try{s.expand.Invoke();}catch(ElementNotAvailableException){}
                        Thread.Sleep(240);continue;
                    }
                }
                // The secondary task window can linger during the launch animation.
                // Revalidate the single visible Mic itself instead of waiting for that window.
                if(!(s.Resume || (s.Ready && !capture))){
                    Thread.Sleep(now<1800?38:145);continue;
                }
                selected=id;resume=s.Resume;
                if(!Session.Unlocked || (!resume && Session.Active) || Find()!=selected)return 2;
                try{if(!s.StillReady(resume)){Thread.Sleep(35);continue;}}
                catch(ElementNotAvailableException){Thread.Sleep(40);continue;}
                catch(InvalidOperationException){Thread.Sleep(40);continue;}
                catch(COMException){Thread.Sleep(40);continue;}
                attempts++;
                now=clock.ElapsedMilliseconds;
                if(attempts==1)firstAction=now;
                lastAction=now;
                try{(resume?s.unmute:s.mic).Invoke();}
                catch(ElementNotAvailableException){}
                catch(InvalidOperationException){}
                catch(COMException){}
                Thread.Sleep(65);
            }
            return attempts==0?3:4;
        }
    }
    [MTAThread] static int Main(string[] args){
        if(args.Length==2 && args[0]=="--watch"){
            try{return Watch(Int32.Parse(args[1]));}catch{return 5;}
        }
        using(var gate=new Mutex(false,@"Local\HeySkydive.Wake.v1")){
            try{
                try{if(!gate.WaitOne(0))return 2;}catch(AbandonedMutexException){}
                bool direct=args.Length==1 && args[0]==Session.DirectArgument;
                if(args.Length!=0 && !direct)return 5;
                return Run(direct);
            }catch(Exception){return 5;}
        }
    }
}
