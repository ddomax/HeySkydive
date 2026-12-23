using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;
static class Session {
    public const string DirectArgument="--direct-visible";
    public const string MouseArgument="--mouse-visible";
    public const int DirectOpened=15, Reopened=16, MouseOpened=17, MouseBusy=18;
    public enum Mode { Reopen, Direct, Mouse }
    public const int PillConfirmed=64;
    public static bool Success(int code){return code==0 || (code>=11 && code<=MouseOpened);}
    const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\OpenAI.Codex_2p2nqsd0c76g0";
    static long Read(string name){return Convert.ToInt64(Registry.GetValue(key,name,0L));}
    public static bool Active {get{ return Read("LastUsedTimeStart")>Read("LastUsedTimeStop"); }}
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    public static bool Unlocked {get{
        var desktop=OpenInputDesktop(0,false,1);
        if(desktop==IntPtr.Zero)return false;
        CloseDesktop(desktop);return true;
    }}
}
