using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace D2X;

public partial class App
{
    static readonly bool recordFrames=Array.IndexOf(Environment.GetCommandLineArgs(),"--morph-frames")>=0;
    string? framePrefix;
    sealed record OrbFrame(byte[] Data,int Width,int Height,double Progress,double Distance);
    // Infer presentation time from the on-screen card edge, not the CPU submission clock.
    static double CardTime(double distance){
        double a=0,b=1;
        for(int i=0;i<24;i++){
            double t=(a+b)/2;
            if(t*t*(3-2*t)<distance)a=t;else b=t;
        }
        return .6*a*(1-a)*(1-a)+a*a*a;
    }
    static OrbFrame[] GrabOrbFrames(int x,int y,int width,int height,int start,int end){
        var screen=GetDC(0);
        var dc=CreateCompatibleDC(screen);
        var bitmap=CreateDIBSection(screen,[40,width,-height,0x200001,0,0,0,0,0,0,0],0,out var bits,0,0);
        var old=SelectObject(dc,bitmap);
        var frames=new OrbFrame[3];
        try{
            if(bits==0)throw new InvalidOperationException("Frame allocation");
            int[] row=new int[width];
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<650){
                if(!BitBlt(dc,0,0,width,height,screen,x,y,0x40cc0020))throw new InvalidOperationException("Frame capture");
                GdiFlush();Marshal.Copy(bits+4*width*(height-72),row,0,width);
                int edge=Array.FindIndex(row,p=>(p&255)-((p>>16)&255)<90 || ((p>>8)&255)-((p>>16)&255)<80);
                double distance=(double)(x+edge-start)/(end-start);
                if(edge<0 || distance<=0)continue;
                if(distance>=1)break;
                double time=CardTime(distance);
                for(int k=0;k<frames.Length;k++){
                    double wanted=(k+1)*.25;
                    if(Math.Abs(time-wanted)>.14 || frames[k]!=null && Math.Abs(time-wanted)>=Math.Abs(frames[k].Progress-wanted))continue;
                    var bytes=frames[k]?.Data??new byte[width*height*4];
                    Marshal.Copy(bits,bytes,0,bytes.Length);
                    frames[k]=new(bytes,width,height,time,distance);
                }
            }
            return frames;
        }finally{
            SelectObject(dc,old);DeleteObject(bitmap);DeleteDC(dc);ReleaseDC(0,screen);
        }
    }
    async Task SaveOrbFrames(OrbFrame[] frames,StreamWriter log,Action<bool,string> check,
        int x0,int y0,int right,int bottom,int x1,int y1,bool dark){
        string folder=Directory.CreateDirectory(FileInApp("frames")).FullName;
        async Task Save(string name,byte[] pixels,int w,int h,bool raw){
            using var stream=new InMemoryRandomAccessStream();
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,raw?BitmapAlphaMode.Premultiplied:BitmapAlphaMode.Ignore,(uint)w,(uint)h,96,96,pixels);
            await encoder.FlushAsync();
            using var reader=new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes=new byte[(int)stream.Size];reader.ReadBytes(bytes);
            File.WriteAllBytes(Path.Combine(folder,framePrefix+"-"+name+".png"),bytes);
        }
        for(int i=0;i<frames.Length;i++){
            var f=frames[i]??throw new InvalidOperationException($"Missing sample {i}");
            log.WriteLine($"Frame {framePrefix} {(i+1)*25} actual={f.Progress:P1}");
            await Save(((i+1)*25).ToString(),f.Data,f.Width,f.Height,false);
            int left=(int)Math.Round(x0+(x1-x0)*f.Distance);
            int top=(int)Math.Round(y0+(y1-y0)*f.Distance);
            int mismatches=0,tone=dark?32:243;
            for(int y=top+15;y<bottom-15;y+=3)
            for(int x=left+15;x<right-15;x+=3){
                int offset=4*(y*f.Width+x);
                for(int ch=0;ch<3;ch++)if(Math.Abs(f.Data[offset+ch]-tone)>4)mismatches++;
            }
            check(mismatches==0,$"{framePrefix} {(i+1)*25}% no lingering controls or black pixels: {mismatches}");
        }
    }
}
