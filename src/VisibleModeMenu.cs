using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

// The selection affects only a visible idle composer. Timing is based on the
// actual activation route returned by Wake.exe, never just on the preference.
sealed class VisibleModeMenu : ToolStripMenuItem {
    const string Reopen="先收起再打开", Direct="直接开麦";
    readonly ToolStripMenuItem reopen=new ToolStripMenuItem(Reopen);
    readonly ToolStripMenuItem direct=new ToolStripMenuItem(Direct);
    readonly string file;
    readonly Action<string> warn;
    volatile bool useDirect;
    public bool UseDirect {get{return useDirect;}}

    public VisibleModeMenu(string root,Action<string> warning){
        file=Path.Combine(root,"visible-mode.txt");
        warn=warning;
        DropDownItems.AddRange(new ToolStripItem[]{reopen,direct});
        reopen.Click+=delegate{SelectMode(false,true);};
        direct.Click+=delegate{SelectMode(true,true);};
        bool saved=false;
        try{saved=File.Exists(file)&&File.ReadAllText(file,Encoding.UTF8).Trim()=="direct";}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        SelectMode(saved,false);
    }
    void SelectMode(bool next,bool save){
        useDirect=next;
        direct.Checked=next;
        reopen.Checked=!next;
        Text="浮条可见时 · "+(next?Direct:Reopen);
        if(!save)return;
        try{File.WriteAllText(file,next?"direct":"reopen",new UTF8Encoding(false));}
        catch(IOException){warn("设置本次生效，未能保存到磁盘");}
        catch(UnauthorizedAccessException){warn("设置本次生效，目录不可写");}
    }
    public void ShowTime(int result,long ms,string detail){
        if(result!=Session.DirectOpened && result!=Session.Reopened)return;
        bool wasDirect=result==Session.DirectOpened;
        var item=wasDirect?direct:reopen;
        item.Text=(wasDirect?Direct:Reopen)+"    上次 "+(ms/1000.0).ToString("0.00")+" 秒";
        item.ToolTipText=detail.Trim();
    }
}
