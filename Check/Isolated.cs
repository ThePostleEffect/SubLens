using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows.Forms;
using SubLens;

static class Isolated
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateDesktopW(string n,IntPtr dev, IntPtr dm, int flags, uint access,IntPtr sa);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr d);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT rect);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L,T,R,B; }
    static void Require(bool ok,string desc)
    {
        if(!ok) throw new Exception("Failed "+desc);
        Console.WriteLine("OK  "+desc);
    }

    public static void Run()
    {
        IntPtr privateDesk=CreateDesktopW("SubLensTest"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,0,0x01FF,IntPtr.Zero);
        if(privateDesk==IntPtr.Zero)throw new Exception("No private desktop");
        var t=new Thread(()=>{
            try
            {
                if(!SetThreadDesktop(privateDesk))throw new Exception("Cannot isolate");
                var app = new System.Windows.Application { ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown };
                app.Startup+=async (_,_)=>{
                    try{ await Exercise(); }
                    catch(Exception e){ Console.WriteLine(e);Environment.ExitCode=1; }
                    finally{app.Shutdown();}
                };
                app.Run();
            }
            catch(Exception e){ Console.WriteLine(e);Environment.ExitCode=1; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        if(!t.Join(55000)) Environment.Exit(4);
        CloseDesktop(privateDesk);
    }
    static async Task Exercise()
    {
        var u = new Studio(new Settings());
        u.Show();
        await Task.Delay(350);
        Console.WriteLine("Studio: "+u.ActualWidth+" * "+u.ActualHeight+" "+u.Status.Text+" "+u.HowTo.Text);
        Require(u.ActualWidth>400&&u.ActualHeight>400,"controls ready");
        u.TargetPick.IsDropDownOpen=true;
        await Task.Delay(180);
        u.TargetPick.SelectedItem=SubLens.Language.Find("French");
        u.TargetPick.IsDropDownOpen=false;
        Require(u.Output.Text=="À demain.","target changes preview");
        for(int j=0;!u.Start.IsEnabled&&j<70;j++)await Task.Delay(80);
        u.Start.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await Task.Delay(250);
        Picker? picker=null;
        foreach(System.Windows.Window window in System.Windows.Application.Current.Windows)
            if(window is Picker live)picker=live;
        Require(picker!=null && picker.IsVisible && u.WindowState==System.Windows.WindowState.Minimized,"main button starts region selection");
        picker!.Close();
        await Task.Delay(200);
        Require(!picker.IsVisible && u.WindowState==System.Windows.WindowState.Normal,"cancel returns to controls");
        u.WindowState=System.Windows.WindowState.Minimized;
        var p=new Picker(Screen.PrimaryScreen!.Bounds,_=>{});
        p.Open();
        await Task.Delay(300);
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(p).Handle,out var pixels);
        Console.WriteLine($"Selection {pixels.L},{pixels.T} ... {pixels.R},{pixels.B} Target={p.Bounds}");
        Require(pixels.R-pixels.L==p.Bounds.Width && pixels.B-pixels.T==p.Bounds.Height,"selector covers test monitor");
        p.Dismiss();
        var rect=new Rectangle(112,118,850,112);
        using var movie=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=rect,BackColor=Color.FromArgb(85,176,30)};
        movie.Show();movie.Refresh();
        await Task.Delay(300);
        using var area=new ScreenArea(rect);
        static bool Match(Bitmap b) => b.GetPixel(16,18).ToArgb()==Color.FromArgb(85,176,30).ToArgb();
        bool sample=false;
        try{sample=Match(area.Capture());}catch(System.ComponentModel.Win32Exception){Console.WriteLine("Inactive desktop. Supplying synthetic frames to OCR.");}
        Console.WriteLine("Synthetic surface available on isolated desktop: "+sample);
        using var overlay=new Captions(rect,new Settings());
        overlay.Open();
        overlay.Write("We leave tomorrow morning.");
        await Task.Delay(280);
        Require(GetWindowDisplayAffinity(overlay.Handle,out uint affinity)&&affinity==0,"ordinary capture visibility after Show");
        Require(GetLayeredWindowAttributes(overlay.Handle,out uint color,out byte alpha,out uint mode)&&color==0xff00fe&&mode==3&&alpha==255,"native color-key transparency active");
        Require(overlay.Bounds==rect,"translation covers selected pixels");
        Require(overlay.Visible,"replacement visible");
        Console.WriteLine("Hit test through overlay: "+(WindowFromPoint(new Point(510,150))==movie.Handle));
        using var canvas=new Bitmap(rect.Width,rect.Height,PixelFormat.Format24bppRgb);
        overlay.DrawToBitmap(canvas,new Rectangle(Point.Empty,rect.Size));
        canvas.Save("overlay.png",ImageFormat.Png);
        if(sample) Require(Match(area.Capture()),"transparent area retains original pixels");
        overlay.Write("");
        Require(!overlay.Visible,"gap hides overlay");
        overlay.Write("The last train leaves at ten o'clock.\nDon't be late.");
        await Task.Delay(180);
        Require(GetWindowDisplayAffinity(overlay.Handle,out affinity)&&affinity==0,"ordinary capture visibility after second cue");
        overlay.DrawToBitmap(canvas,new Rectangle(Point.Empty,rect.Size));
        canvas.Save("double.png",ImageFormat.Png);
        overlay.Write("");
        var translator=new LocalTranslator();
        await translator.Connect(default);
        await translator.Warm(default);
        using var reader=new SubtitleReader();
        using var first=Check.Caption("¿Dónde está la estación de tren?",w:rect.Width,h:rect.Height);
        using var next=Check.Caption("Nous partons demain matin.",w:rect.Width,h:rect.Height,yellow:true);
        using var blank=Check.Caption("",w:rect.Width,h:rect.Height);
        using var last=Check.Caption("明日、駅で会いましょう。","Yu Gothic",w:rect.Width,h:rect.Height);
        var frames=new[]{first,next,blank,last,blank};
        int i=0;
        var total=Stopwatch.StartNew();
        movie.BackgroundImage=first;movie.Refresh();
        var testToken=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        Repair? map=null;
        overlay.FrameProvider=()=>frames[Math.Min(i,frames.Length-1)];
        var loop=new Watch((s,t)=>translator.Translate(s,SubLens.Language.Auto,SubLens.Language.Find("English"),t),value=>{
            overlay.Write(value,0,map);
            if (value==" ")return;
            Console.WriteLine("Cue "+i+" after "+total.ElapsedMilliseconds+"ms: "+value);
            if (value.Length>0)
            {
                if(i==0) Require(value.Contains("station",StringComparison.OrdinalIgnoreCase),"translated train station question");
                else if(i==1) Require(value.Contains("tomorrow",StringComparison.OrdinalIgnoreCase),"second line replaced first");
                else if(i==3) Require(value.Contains("station",StringComparison.OrdinalIgnoreCase),"translated Japanese");
                else throw new Exception("Unexpected subtitle");
            }
            else Require(i==2||i==4,"empty frame clears previous text");
            if(value.Length>0)
            {
                Require(map!=null,"found an ink stencil");
                overlay.DrawToBitmap(canvas,new Rectangle(Point.Empty,rect.Size));
                var check=new int[rect.Width*rect.Height];
                Pixels.Read(canvas,check);
                int transparent=Array.FindAll(check,v=>(v&0xffffff)==Repair.Key).Length;
                Require(transparent>check.Length*.58 && transparent<check.Length*.998,"only part of the transparent area is painted");
            }
            i++;
            if(i==frames.Length) {testToken.Cancel();return;}
            movie.BackgroundImage=frames[i];movie.Refresh();
            total.Restart();
        },r=>map=Repair.Build(frames[i],r));
        try {await loop.Run(()=>reader.Read(sample ? area.Capture():frames[i],SubLens.Language.Auto),testToken.Token);}
        catch(OperationCanceledException){}
        Require(i==5,"all live cue transitions completed");
        movie.BackgroundImage=null;
        overlay.Close();
        movie.Close();
        u.Hide();
        Console.WriteLine("Done");
    }
}
