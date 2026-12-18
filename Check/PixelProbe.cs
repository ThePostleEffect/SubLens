using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Box=Vortice.Mathematics.Box;
using SubLens;
using Point=System.Drawing.Point;
using Rectangle=System.Drawing.Rectangle;

internal sealed class PixelProbe : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(nint hwnd,out uint value);
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams
    {
        get {var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x80000;return p;}
    }
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(nint window,nint screen,ref Point loc,ref Size size,nint src,ref Point origin,uint key,ref uint blend,uint flags);
    [DllImport("gdi32.dll")]static extern nint CreateCompatibleDC(nint parent);
    [DllImport("gdi32.dll")]static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(nint dc);
    void Supply(Bitmap source)
    {
        using var rgb=new Bitmap(source.Width,source.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(rgb))g.DrawImageUnscaled(source,0,0);
        var image=rgb.GetHbitmap(Color.Black);
        var dc=CreateCompatibleDC(0);
        var old=SelectObject(dc,image);
        var here=Location;var size=Size;var zero=Point.Empty;uint blend=0x00ff0000;
        try
        {
            if(!UpdateLayeredWindow(Handle,0,ref here,ref size,dc,ref zero,0,ref blend,2))throw new System.ComponentModel.Win32Exception();
        }
        finally{SelectObject(dc,old);DeleteObject(image);DeleteDC(dc);}
    }
    static void Require(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine(" OK  "+label);
    }
    static void Pump(int ms)
    {
        var sw=Stopwatch.StartNew();
        do {Application.DoEvents();Thread.Sleep(7);}while(sw.ElapsedMilliseconds<ms);
        DwmFlush();
    }
    // Like DXGI monitor capture in OBS, but pull back a single diagnostic pixel only.
    static bool CheckDisplay(Point dot,Color want)
    {
        using var dev=D3D11.D3D11CreateDevice(DriverType.Hardware,DeviceCreationFlags.BgraSupport,[FeatureLevel.Level_11_0]);
        using var dx=dev.QueryInterface<IDXGIDevice>();
        using var adapter=dx.GetAdapter();
        using var context=dev.ImmediateContext;
        using var result=dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,1,1,mipLevels:1,
            bindFlags:BindFlags.None,usage:ResourceUsage.Staging,cpuAccessFlags:CpuAccessFlags.Read));
        for(uint i=0;adapter.EnumOutputs(i,out var source).Success;i++)
        {
            using var output=source;
            var rect=output.Description.DesktopCoordinates;
            if(!Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom).Contains(dot))continue;
            int x=dot.X-rect.Left,y=dot.Y-rect.Top;
            using var window=output.QueryInterface<IDXGIOutput1>();
            using var dup=window.DuplicateOutput(dev);
            for(int j=0;j<4;j++)
            {
                if(dup.AcquireNextFrame(300,out _,out var acquired).Failure)continue;
                try
                {
                    using var owned=acquired;
                    using var data=owned.QueryInterface<ID3D11Texture2D>();
                    context.CopySubresourceRegion(result,0,0,0,0,data,0,new Box(x,y,0,x+1,y+1,1));
                    var mapped=context.Map(result,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                    try {if(Pixels.Delta(Marshal.ReadInt32(mapped.DataPointer),want.ToArgb())<=4)return true;}
                    finally{context.Unmap(result,0);}
                }
                finally {dup.ReleaseFrame();}
            }
        }
        return false;
    }

    public static void Test()
    {
        var initial=GetForegroundWindow();
        var screen=Screen.PrimaryScreen!.Bounds;
        var pos=new Point(screen.Right-1,screen.Bottom-1);
        // The remainder of this synthetic player is offscreen. Neither form takes focus.
        var rect=new Rectangle(pos,new Size(820,136));
        foreach(var display in Screen.AllScreens)
        {
            var intersection=Rectangle.Intersect(display.Bounds,rect);
            if(intersection.Width*intersection.Height>1)throw new Exception("No spare display corner for probe.");
        }
        using var first=Check.Caption("¿Dónde está la estación de tren?",w:rect.Width,h:rect.Height);
        using var next=Check.Caption("Nous partons demain matin.",w:rect.Width,h:rect.Height,yellow:true);
        using var player=new PixelProbe {FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None,
            TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=rect,BackgroundImage=first};
        using var overlay=new Captions(rect,new Settings());
        var tag=Color.FromArgb(41,35,49);
        overlay.Paint+=(_,e)=>{using var b=new SolidBrush(tag);e.Graphics.FillRectangle(b,0,0,1,1);};
        using var ocr=new SubtitleReader();
        var translator=new LocalTranslator();
        System.Threading.Tasks.Task.Run(()=>translator.Connect(default)).GetAwaiter().GetResult();
        System.Threading.Tasks.Task.Run(()=>translator.Warm(default)).GetAwaiter().GetResult();
        ocr.Read(first,Language.Auto);
        Require(player.Bounds==rect && overlay.Bounds==rect,"one visible test pixel");
        player.Supply(first);player.Show();player.Supply(first);Pump(120);
        var h=player.Handle;
        var win=new MovieWindow(h,player.Bounds,player.Bounds,(uint)Environment.ProcessId);
        using var capture=new MovieSource(win,rect);
        var opening=System.Threading.Tasks.Task.Run(()=>capture.Start(default));
        while(!opening.IsCompleted)Pump(18);
        opening.GetAwaiter().GetResult();player.Supply(first);Pump(300);
        Console.WriteLine("Window frames received: "+capture.Sequence);
        overlay.FrameProvider=()=>capture.Read();
        overlay.Open();
        string Show(string phrase)
        {
            var image=capture.Read();
            var read=ocr.Read(image,Language.Auto);
            Console.WriteLine("Player source: "+read.Text);
            Require(read.Text.Contains(phrase),"OCR of movie window");
            var plan=Repair.Build(image,read)??throw new Exception("No source mask");
            var answer=System.Threading.Tasks.Task.Run(()=>translator.Translate(read.Text,Language.Auto,Language.Find("English"),default)).GetAwaiter().GetResult();
            Console.WriteLine("Translation: "+answer);
            overlay.Write(answer,0,plan);
            overlay.Refresh();Pump(130);
            Require(overlay.Visible && GetWindowDisplayAffinity(overlay.Handle,out var affinity) && affinity==0,"overlay available for sharing");
            using var composite=new Bitmap(rect.Width,rect.Height);
            overlay.DrawToBitmap(composite,new Rectangle(Point.Empty,rect.Size));
            var rgb=new int[rect.Width*rect.Height];
            Pixels.Read(composite,rgb);
            Require(Array.FindAll(rgb,v=>(v&0xffffff)!=Repair.Key).Length>1000,"translation pixels actually painted");
            return answer;
        }
        Require(Show("estación").Contains("station",StringComparison.OrdinalIgnoreCase),"Spanish translated");
        Require(CheckDisplay(pos,tag),"DXGI monitor capture sees the overlay marker");
        using var screenProbe=new ScreenArea(new Rectangle(pos,new Size(1,1)));
        Require(Pixels.Delta(screenProbe.Capture().GetPixel(0,0).ToArgb(),tag.ToArgb())<4,"composited display contains the translated layer");
        player.Supply(first);Pump(100);
        var stable=ocr.Read(capture.Read(),Language.Auto);
        Require(stable.Text.Contains("estación"),"original remains readable under the live English overlay");
        player.Supply(next);Pump(160);
        Require(Show("demain").Contains("tomorrow",StringComparison.OrdinalIgnoreCase),"new subtitle arrives under the overlay");
        Require(ocr.Read(capture.Read(),Language.Auto).Text.Contains("demain"),"no self-translation on next cue");
        overlay.Close();player.Close();
        Require(initial==GetForegroundWindow(),"focus preserved");
    }
}





