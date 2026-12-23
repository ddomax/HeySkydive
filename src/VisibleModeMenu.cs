using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

sealed class VisibleModeMenu : ToolStripMenuItem {
    static readonly string[] Titles={"先收起再打开","直接开麦（实验）","模拟手点麦克风"};
    static readonly string[] Keys={"reopen","direct","mouse"};
    readonly string file;
    readonly Action<string> warn;
    volatile Session.Mode selected;
    public Session.Mode SelectedMode {get{return selected;}}
    public VisibleModeMenu(string root,Action<string> warning){
        file=Path.Combine(root,"visible-mode.txt");
        warn=warning;
        for(int i=0;i<Titles.Length;i++){
            var mode=(Session.Mode)i;
            var item=new ToolStripMenuItem(Titles[i]);
            item.Click+=delegate{SelectMode(mode,true);};
            if(mode==Session.Mode.Mouse)item.ToolTipText="短暂移动鼠标，点击并复位。操作中或目标不确定时跳过。";
            DropDownItems.Add(item);
        }
        int saved=0;
        try{if(File.Exists(file))saved=Array.IndexOf(Keys,File.ReadAllText(file,Encoding.UTF8).Trim());}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        SelectMode((Session.Mode)Math.Max(0,saved),false);
    }
    void SelectMode(Session.Mode mode,bool save){
        selected=mode;
        for(int i=0;i<Titles.Length;i++)((ToolStripMenuItem)DropDownItems[i]).Checked=i==(int)mode;
        Text="浮条可见时 · "+Titles[(int)mode];
        if(!save)return;
        try{File.WriteAllText(file,Keys[(int)mode],new UTF8Encoding(false));}
        catch(IOException){warn("设置本次生效，未能保存到磁盘");}
        catch(UnauthorizedAccessException){warn("设置本次生效，目录不可写");}
    }
    public void ShowTime(int result,string timing,string detail){
        int slot=result==Session.DirectOpened?1:result==Session.Reopened?0:result==Session.MouseOpened?2:-1;
        if(slot<0)return;
        var item=DropDownItems[slot];
        item.Text=Titles[slot]+"    "+timing;
        item.ToolTipText=detail.Trim();
    }
}
