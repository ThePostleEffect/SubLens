using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PixelRect = System.Drawing.Rectangle;
using Pixel = System.Drawing.Point;
using Screen = System.Windows.Forms.Screen;
using Path = System.Windows.Shapes.Path;

namespace SubLens;

internal static class Native
{
    public const int Hotkey = 4309;
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pixel point);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    public static Pixel Cursor => GetCursorPos(out Pixel p) ? p : Pixel.Empty;
    public static Brush Color(string c) => (Brush)new BrushConverter().ConvertFromString(c)!;
    public static void Locate(Window w, PixelRect r)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowPos(h, new IntPtr(-1),r.Left,r.Top,r.Width,r.Height,0x10 | 0x200);
    }
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);
    public static void PositionLayer(IntPtr h, PixelRect bounds)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041)) throw new NotSupportedException("Windows version "+Environment.OSVersion);
        // COLORREF stores RGB in reverse order. Only pixels marked by the compositor disappear.
        if(!SetLayeredWindowAttributes(h,0xff00fe,255,3)) throw new NotSupportedException("layer "+Marshal.GetLastWin32Error());
        if(!SetWindowPos(h,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,0x10|0x200))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
}

internal sealed class PickSession
{
    Picker[] panes = [];
    bool finished;
    Action<PixelRect?> complete;
    internal PickSession(Action<PixelRect?> callback) { complete = callback; }
    public void Begin()
    {
        var active = Screen.FromPoint(Native.Cursor);
        panes = Screen.AllScreens.Select(s => new Picker(s.Bounds, Finish)).ToArray();
        foreach (var p in panes) p.Open();
        var first = panes.FirstOrDefault(p => p.Bounds == active.Bounds) ?? panes.First();
        first.Activate();
        first.Focus();
    }
    public void Finish(PixelRect? rect)
    {
        if (finished) return;
        finished = true;
        foreach (var pane in panes) pane.Dismiss();
        complete(rect);
    }
}

internal sealed class Picker : Window
{
    public PixelRect Bounds { get; }
    readonly Canvas layer = new() { Background = Native.Color("#01000000") };
    readonly Path tint = new() { Fill = Native.Color("#77060B19") };
    readonly Rectangle outline = new() { Stroke = Native.Color("#FFD2BCFF"), StrokeThickness = 2, RadiusX=3, RadiusY=3 };
    readonly Rectangle expanded = new() { Stroke = Native.Color("#C9E3D7FF"), StrokeThickness = 1, RadiusX=3, RadiusY=3, StrokeDashArray=new DoubleCollection([5,5]) };
    readonly Ellipse dot = new() { Width=13,Height=13,Fill=Native.Color("#FFAD7BFF"),Stroke=Brushes.White,StrokeThickness=2 };
    readonly Ellipse ring = new() { Width=29,Height=29,Stroke=Native.Color("#C6FFFFFF"),StrokeThickness=1,Fill=Native.Color("#376441A6") };
    readonly Border help = new() { Background=Native.Color("#F4121321"),BorderThickness=new Thickness(1),BorderBrush=Native.Color("#FF48465D"),
        CornerRadius=new CornerRadius(12),Padding=new Thickness(18,12,18,12) };
    readonly TextBlock message = new() { Foreground=Brushes.White,FontFamily=new FontFamily("Segoe UI"),FontSize=15,FontWeight=FontWeights.SemiBold };
    readonly Action<PixelRect?> finish;
    Pixel? start;
    bool dismissing;
    const string Instruction = "Drag across the subtitle width. The dotted area includes extra lines.     Esc to cancel";

    public Picker(PixelRect bounds, Action<PixelRect?> done)
    {
        Bounds = bounds;
        finish = done;
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=false;
        Title="SubLens selection"; Cursor=Cursors.None; Width=240; Height=110;
        Content=layer;
        layer.Children.Add(tint);
        layer.Children.Add(expanded);
        layer.Children.Add(outline);
        help.Child=message;
        message.Text=Instruction;
        layer.Children.Add(help); layer.Children.Add(ring); layer.Children.Add(dot);
        SizeChanged+=(_,_)=>Update();
        MouseMove+=(_,_)=>Update();
        MouseLeave+=(_,_)=>Update();
        MouseLeftButtonDown+=(_,e)=>
        {
            start=Constrain(Native.Cursor); CaptureMouse(); message.Text=Instruction; Update(); e.Handled=true;
        };
        MouseLeftButtonUp+=(_,e)=>
        {
            if (!start.HasValue) return;
            var area=Selection(Constrain(Native.Cursor));
            start=null;
            ReleaseMouseCapture();
            e.Handled=true;
            if (area.Width < 60 || area.Height < 16)
                message.Text="Drag a wider box around one or two lines     ·     Esc to cancel";
            else if ((long)area.Width*area.Height>12000000)
                message.Text="Draw a smaller box around just the subtitle lines";
            else { finish(area); return; }
            Update();
        };
        MouseRightButtonDown+=(_,_)=>finish(null);
        PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) {e.Handled=true; finish(null);} };
        Closing+=(_,e)=>{ if(!dismissing) { e.Cancel=true; Dispatcher.BeginInvoke(()=>finish(null)); } };
    }

    public void Open()
    {
        Native.Locate(this,Bounds);
        Show();
        Native.Locate(this,Bounds);
        Update();
    }

    public void Dismiss() { dismissing=true; ReleaseMouseCapture(); Close(); }

    Pixel Constrain(Pixel p) => new(Math.Clamp(p.X,Bounds.Left,Bounds.Right),Math.Clamp(p.Y,Bounds.Top,Bounds.Bottom));
    PixelRect Selection(Pixel p)
    {
        Pixel a=start??p;
        return PixelRect.FromLTRB(Math.Min(a.X,p.X), Math.Min(a.Y,p.Y), Math.Max(a.X,p.X), Math.Max(a.Y,p.Y));
    }

    internal static void Place(UIElement e,double x,double y)
    {
        Canvas.SetLeft(e,x);Canvas.SetTop(e,y);
    }
    void Update()
    {
        if (!IsVisible || dismissing || ActualWidth<=0 || ActualHeight<=0) return;
        var raw=Native.Cursor;
        var p=Constrain(raw);
        var pt=PointFromScreen(new Point(p.X,p.Y));
        dot.Visibility=ring.Visibility=Bounds.Contains(raw) || start.HasValue ? Visibility.Visible : Visibility.Hidden;
        Place(dot,pt.X-6.5,pt.Y-6.5); Place(ring,pt.X-14.5,pt.Y-14.5);
        var full=new RectangleGeometry(new Rect(0,0,ActualWidth,ActualHeight));
        expanded.Visibility=outline.Visibility=start.HasValue ? Visibility.Visible : Visibility.Hidden;
        if (start.HasValue)
        {
            var from=PointFromScreen(new Point(start.Value.X,start.Value.Y));
            var r=new Rect(from,pt);
            Place(outline,r.Left,r.Top); outline.Width=r.Width; outline.Height=r.Height;
            var a=ScanBand.Around(Selection(p),Bounds).Area;
            var band=new Rect(PointFromScreen(new Point(a.Left,a.Top)),PointFromScreen(new Point(a.Right,a.Bottom)));
            Place(expanded,band.Left,band.Top); expanded.Width=band.Width; expanded.Height=band.Height;
            tint.Data=new CombinedGeometry(GeometryCombineMode.Exclude,full,new RectangleGeometry(band));
        }
        else tint.Data=full;
        help.Measure(new Size(ActualWidth,ActualHeight));
        double top = (start.HasValue ? start.Value.Y-Bounds.Top : p.Y-Bounds.Top) < Bounds.Height*.25 ? ActualHeight-help.DesiredSize.Height-36 : 36;
        Place(help,(ActualWidth-help.DesiredSize.Width)/2,top);
    }
}

// Color-key transparency leaves the actual video visible outside the ink.
internal sealed class Captions : System.Windows.Forms.Form
{
    readonly DispatcherTimer timer = new();
    readonly PixelRect area;
    protected override bool ShowWithoutActivation => true;
    protected override System.Windows.Forms.CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // WS_EX_LAYERED, WS_EX_TRANSPARENT, WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE.
            p.ExStyle |= 0x80000|0x20|0x80|0x08000000;
            return p;
        }
    }
    public Captions(PixelRect region, Settings options)
    {
        area=region; settings=options;
        compositor=new Compositor(area.Size);
        AutoScaleMode=System.Windows.Forms.AutoScaleMode.None;
        FormBorderStyle=System.Windows.Forms.FormBorderStyle.None;
        StartPosition=System.Windows.Forms.FormStartPosition.Manual;
        ShowInTaskbar=false; ControlBox=false; TopMost=true;
        DoubleBuffered=true;
        BackColor=System.Drawing.Color.FromArgb(254,0,255);
        Bounds=area;
        timer.Tick+=(_,_)=>Write("");
        FormClosed+=(_,_)=>timer.Stop();
    }

    readonly DispatcherTimer refresh=new() { Interval=TimeSpan.FromMilliseconds(32) };
    readonly Compositor compositor;
    Lettering? title;
    Repair? current;
    readonly Settings settings;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<System.Drawing.Bitmap?>? FrameProvider {get;set;}
    public void Open()
    {
        Native.PositionLayer(Handle,area);
        refresh.Tick+=(_,_)=>Render();
    }
    public void Write(string s,int hintMs=0,Repair? plan=null)
    {
        if(IsDisposed)return;
        timer.Stop();refresh.Stop();
        if(s.Length==0)
        {
            current=null; title=null; Hide();return;
        }
        current=plan;
        title=new Lettering(s,area.Size,plan,settings,hintMs>0);
        Render();
        if(!Visible)
        {
            Show();
            Native.PositionLayer(Handle,area);
        }
        if(plan!=null)refresh.Start();
        if(hintMs>0) {timer.Interval=TimeSpan.FromMilliseconds(hintMs);timer.Start();}
    }
    void Render()
    {
        if(title==null || IsDisposed)return;
        try
        {
            // The player-only capture is the sole input for both reading and painting.
            var frame=current==null?null:FrameProvider?.Invoke();
            compositor.Draw(frame,current,title);
            Invalidate();
        }
        catch(System.ComponentModel.Win32Exception) { Hide();refresh.Stop(); }
    }
    protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(compositor.Layer,0,0);
        base.OnPaint(e);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            timer.Stop();refresh.Stop();FrameProvider=null;
            compositor?.Dispose();current=null; title=null;
        }
        base.Dispose(disposing);
    }
}
