using System;
using System.Drawing;
using System.Windows.Automation;

// Skydive draws four narrow, centered bars inside the 24-DIP Mic button.
// Keep only the measured heights between samples.
sealed class WaveformMonitor {
    Rectangle lastBounds;
    int[] previous;
    bool moving;
    public void Reset(){previous=null;moving=false;}

    public bool Observe(AutomationElement button,Func<int,int,bool> isTarget){
        try{
            var r=button.Current.BoundingRectangle;
            if(r.IsEmpty || r.Width<16 || r.Width>120 || Math.Abs(r.Width-r.Height)>3){
                Reset();return false;
            }
            int size=(int)Math.Round(r.Width*0.82);
            var area=new Rectangle((int)Math.Round(r.Left+(r.Width-size)/2),
                                   (int)Math.Round(r.Top+(r.Height-size)/2),size,size);
            if(!isTarget(area.Left,area.Top)||!isTarget(area.Right-1,area.Bottom-1)||
               !isTarget(area.Right-1,area.Top)||!isTarget(area.Left,area.Bottom-1)||
               !isTarget(area.Left+size/2,area.Top+size/2)){Reset();return false;}
            using(var bitmap=new Bitmap(size,size)){
                using(var g=Graphics.FromImage(bitmap))
                    g.CopyFromScreen(area.Location,Point.Empty,area.Size);
                int[] heights=Measure(bitmap);
                if(heights==null){Reset();return false;}
                if(area!=lastBounds){Reset();lastBounds=area;}
                if(previous!=null)for(int i=0;i<4;i++){
                    if(Math.Abs(heights[i]-previous[i])>=Math.Max(2,size/16))moving=true;
                }
                previous=heights;
                return moving;
            }
        }catch(ElementNotAvailableException){Reset();return false;}
        catch(InvalidOperationException){Reset();return false;}
        catch(System.ComponentModel.Win32Exception){Reset();return false;}
        catch(System.Runtime.InteropServices.ExternalException){Reset();return false;}
    }

    static int Luma(Color c){return (77*c.R+150*c.G+29*c.B)>>8;}
    static int[] Measure(Bitmap b){
        int n=b.Width, mid=n/2;
        int bg=(Luma(b.GetPixel(0,mid))+Luma(b.GetPixel(n-1,mid)))/2;
        var heights=new int[4];int runs=0,first=0,last=0,previousCenter=-1;
        for(int x=1;x<n-1;){
            if(Math.Abs(Luma(b.GetPixel(x,mid))-bg)<48){x++;continue;}
            int start=x;
            while(x<n-1&&Math.Abs(Luma(b.GetPixel(x,mid))-bg)>=48)x++;
            int center=(start+x-1)/2;
            if(runs>=4 || x-start>Math.Ceiling(n*.17))return null;
            if(runs==0)first=start;
            if(runs>0&&(center-previousCenter<n*.12||center-previousCenter>n*.30))return null;
            previousCenter=center;last=x;
            int top=mid,bottom=mid;
            while(top>0&&Math.Abs(Luma(b.GetPixel(center,top-1))-bg)>=48)top--;
            while(bottom<n-1&&Math.Abs(Luma(b.GetPixel(center,bottom+1))-bg)>=48)bottom++;
            if(top==0||bottom==n-1||Math.Abs(top+bottom-2*mid)>Math.Max(3,n*.12))return null;
            heights[runs++]=bottom-top+1;
        }
        return runs==4 && Math.Abs(first+last-n)<=Math.Max(4,n*.16)?heights:null;
    }
}
