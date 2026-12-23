using System;
using System.Diagnostics;

// Measures the actual PCM delivered to KeywordSpotter, including silence.
// The UI samples the default endpoint separately to detect a stuck input stream.
sealed class CaptureHealth {
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly object sync=new object();
    long lastFrame,lastSignal,previousPoll,lastRecovery=-60000;
    int emptyWindows;
    float windowPeak,displayPeak;
    bool listening;

    public void Begin(){
        lock(sync){
            listening=true;
            lastFrame=previousPoll=clock.ElapsedMilliseconds;
            lastSignal=-1;
            windowPeak=displayPeak=0;
            emptyWindows=0;
        }
    }
    public void End(){lock(sync){listening=false;}}
    public void OnDecodedFrame(float peak){
        lock(sync){
            lastFrame=clock.ElapsedMilliseconds;
            windowPeak=Math.Max(windowPeak,peak);
            if(peak>=0.01f)lastSignal=lastFrame;
        }
    }
    public bool Stalled {get{lock(sync){return listening&&clock.ElapsedMilliseconds-lastFrame>4500;}}}

    public bool Poll(float endpointPeak){
        lock(sync){
            if(!listening)return false;
            long now=clock.ElapsedMilliseconds;
            if(now-previousPoll<1000)return false;
            previousPoll=now;
            displayPeak=windowPeak;
            windowPeak=0;
            // Require repeated evidence from the endpoint, and near-zero PCM in
            // the callback. A genuinely quiet room does not cause reopen loops.
            emptyWindows=endpointPeak>=0.02f && displayPeak<=1f/32768f ? emptyWindows+1 : 0;
            if(emptyWindows<3 || now-lastRecovery<60000)return false;
            emptyWindows=0;lastRecovery=now;return true;
        }
    }
    public string Describe(){
        lock(sync){
            if(!listening)return "唤醒器输入 · 当前已释放";
            if(clock.ElapsedMilliseconds-lastFrame>4500)return "唤醒器输入 · 未收到新音频";
            string level=displayPeak>0 ? (20*Math.Log10(displayPeak)).ToString("0")+" dBFS" : "数字静音";
            string recent=lastSignal<0?"本次尚无明显输入":((clock.ElapsedMilliseconds-lastSignal)/1000)+" 秒前有输入";
            return "唤醒器输入 · "+level+" · "+recent;
        }
    }
}
