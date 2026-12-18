using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Box=Vortice.Mathematics.Box;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using Rectangle=System.Drawing.Rectangle;
using Point=System.Drawing.Point;

namespace SubLens;

internal sealed class MovieUnavailable(string message, Exception? cause=null) : Exception(message,cause);

internal readonly record struct MovieWindow(nint Handle, Rectangle Frame, Rectangle Whole, uint ProcessId)
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int L,T,R,B; public readonly Rectangle Bounds=>Rectangle.FromLTRB(L,T,R,B); }
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point pt);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint h,uint which);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h,out Rect rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h,int attr,out Rect rect,int len);

    static nint Top(Point p)=>GetAncestor(WindowFromPoint(p),2);
    static Rectangle VisibleBounds(nint hwnd,Rectangle whole)
        => DwmGetWindowAttribute(hwnd,9,out var r,16)==0 && r.R>r.L ? r.Bounds:whole;

    public static MovieWindow Find(Rectangle selection)
    {
        var h=Top(new Point(selection.Left+selection.Width/2,selection.Top+selection.Height/2));
        GetWindowThreadProcessId(h,out uint pid);
        if(h==0 || pid==0 || pid==Environment.ProcessId || h==GetDesktopWindow() || h==GetShellWindow()
            || !IsWindowVisible(h)|| IsIconic(h) || !GetWindowRect(h,out var bounds))
            throw new MovieUnavailable("Select the subtitles directly on a visible movie or browser window.");
        return new(h,VisibleBounds(h,bounds.Bounds),bounds.Bounds,pid);
    }
    public void Check()
    {
        GetWindowThreadProcessId(Handle,out var pid);
        if(pid!=ProcessId || !IsWindowVisible(Handle)||IsIconic(Handle)||!GetWindowRect(Handle,out var r))
            throw new MovieUnavailable("The player is closed or minimized. Restore the movie and select its subtitles again.");
        if(VisibleBounds(Handle,r.Bounds)!=Frame)
            throw new MovieUnavailable("The movie window moved or changed size. Choose New area to line up the translation.");
    }
    public bool OnTop(Rectangle band)
    {
        var h=Top(new Point(band.X+band.Width/2,band.Y+band.Height/2));
        if(h==Handle)return true;
        GetWindowThreadProcessId(h,out uint pid);
        return pid==Environment.ProcessId;
    }
    public Rectangle SurfaceBounds(int width,int height)
    {
        int Error(Rectangle b)=>Math.Abs(b.Width-width)+Math.Abs(b.Height-height);
        var basis=Error(Frame)<=Error(Whole)?Frame:Whole;
        if(Error(basis)>5)throw new MovieUnavailable("The player changed size. Choose New area and select the subtitles again.");
        return new Rectangle(basis.X,basis.Y,width,height);
    }
}

// Capture a single top-level HWND. No display pixels or SubLens output ever enter the OCR path.
internal sealed class MovieSource : IDisposable
{
    [ComImport,Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICaptureInterop
    {
        [PreserveSig] int CreateForWindow(nint window,in Guid iid,out nint item);
    }
    [ComImport,Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAccess
    {
        [PreserveSig] int GetInterface(in Guid iid,out nint ptr);
    }
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);
    static GraphicsCaptureItem ForWindow(nint hwnd)
    {
        using var factory=ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop=factory.AsInterface<ICaptureInterop>();
        var guid=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        Marshal.ThrowExceptionForHR(interop.CreateForWindow(hwnd,guid,out var ptr));
        try {return GraphicsCaptureItem.FromAbi(ptr);}
        finally {Marshal.Release(ptr);}
    }
    static IDirect3DDevice ToWinRT(ID3D11Device device)
    {
        using var dxgi=device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer,out var ptr));
        try {return MarshalInterface<IDirect3DDevice>.FromAbi(ptr);}
        finally {Marshal.Release(ptr);}
    }
    readonly object gate=new();
    readonly MovieWindow target;
    readonly Rectangle screenBand;
    readonly int[] pixels;
    readonly TaskCompletionSource first=new(TaskCreationOptions.RunContinuationsAsynchronously);
    ID3D11Device? device;
    ID3D11DeviceContext? context;
    ID3D11Texture2D? stage;
    IDirect3DDevice? bridge;
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    MovieUnavailable? fault;
    bool disposed;
    public long Sequence {get;private set;}
    public Bitmap Current {get;}
    public Bitmap Presentation {get;}
    public MovieSource(MovieWindow window, Rectangle band)
    {
        target=window;
        screenBand=band;
        pixels=new int[band.Width*band.Height];
        Current=new Bitmap(band.Width,band.Height,PixelFormat.Format32bppRgb);
        Presentation=new Bitmap(band.Width,band.Height,PixelFormat.Format32bppRgb);
    }
    public async Task Start(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            target.Check();
            if(!GraphicsCaptureSession.IsSupported())throw new MovieUnavailable("Window capture is unavailable. Use a supported Windows desktop session.");
            item=ForWindow(target.Handle);
            var size=item.Size;
            target.SurfaceBounds(size.Width,size.Height);
            D3D11.D3D11CreateDevice(null,DriverType.Hardware,DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1,FeatureLevel.Level_11_0],out device,out context).CheckError();
            bridge=ToWinRT(device!);
            stage=device!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,(uint)screenBand.Width,(uint)screenBand.Height,
                mipLevels:1,bindFlags:BindFlags.None,usage:ResourceUsage.Staging,cpuAccessFlags:CpuAccessFlags.Read));
            pool=Direct3D11CaptureFramePool.CreateFreeThreaded(bridge,DirectXPixelFormat.B8G8R8A8UIntNormalized,2,size);
            session=pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled=false;
            if(OperatingSystem.IsWindowsVersionAtLeast(10,0,26100))
            {
                session.IncludeSecondaryWindows=false;
                session.MinUpdateInterval=TimeSpan.FromMilliseconds(26);
            }
            pool.FrameArrived+=OnFrame;
            item.Closed+=Closed;
            session.StartCapture();
            await first.Task.WaitAsync(TimeSpan.FromSeconds(5),token).ConfigureAwait(false);
        }
        catch(OperationCanceledException) {throw;}
        catch(MovieUnavailable){throw;}
        catch(Exception e){ throw new MovieUnavailable("No usable window capture. Select the video inside a visible, windowed player. Protected playback may block capture.",e); }
    }
    void Closed(GraphicsCaptureItem sender,object args)
    {
        lock(gate) if(!disposed) Fail(new MovieUnavailable("The player window closed. Select a new movie window."));
    }
    void Fail(Exception e)
    {
        fault=e as MovieUnavailable??new MovieUnavailable("Capture was interrupted. Restore the player and choose New area.",e);
        first.TrySetException(fault);
    }
    void OnFrame(Direct3D11CaptureFramePool sender,object args)
    {
        lock(gate)
        {
            if(disposed || fault!=null)return;
            try
            {
                using var frame=sender.TryGetNextFrame();
                if(frame==null)return;
                var sz=frame.ContentSize;
                if(sz.Width<1 || sz.Height<1)return;
                var window=target.SurfaceBounds(sz.Width,sz.Height);
                var visible=Rectangle.Intersect(screenBand,window);
                if(visible.Width<1||visible.Height<1)throw new MovieUnavailable("Select the area inside the video window.");
                using var surface=frame.Surface;
                Marshal.ThrowExceptionForHR(surface.As<IAccess>().GetInterface(typeof(ID3D11Texture2D).GUID,out var native));
                using var texture=new ID3D11Texture2D(native);
                int x=visible.Left-window.X, y=visible.Top-window.Y;
                var desc=texture.Description;
                if(x+visible.Width>desc.Width || y+visible.Height>desc.Height)return;
                // Only the selected subtitle band leaves GPU memory. Rows extending past
                // the player boundary remain blank, never filled from the desktop.
                context!.CopySubresourceRegion(stage!,0,0,0,0,texture,0,new Box(x,y,0,x+visible.Width,y+visible.Height,1));
                var mapped=context.Map(stage!,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                try
                {
                    int off=(visible.Top-screenBand.Top)*screenBand.Width+visible.Left-screenBand.Left;
                    for(int r=0;r<visible.Height;r++)
                        Marshal.Copy(mapped.DataPointer+r*(int)mapped.RowPitch,pixels,off+r*screenBand.Width,visible.Width);
                }
                finally {context.Unmap(stage!,0);}
                Sequence++;first.TrySetResult();
            }
            catch(Exception ex){Fail(ex);}
        }
    }
    public Bitmap Read()
    {
        target.Check();
        lock(gate)
        {
            if(fault!=null)throw fault;
            ObjectDisposedException.ThrowIf(disposed,this);
            Pixels.Write(Current,pixels);
            return Current;
        }
    }
    public Bitmap? ForDisplay()
    {
        if(!target.OnTop(screenBand))return null;
        lock(gate)
        {
            if(disposed || fault!=null || Sequence==0)return null;
            Pixels.Write(Presentation,pixels);
            return Presentation;
        }
    }
    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            disposed=true;
            Array.Clear(pixels);
        }
        if(item!=null)item.Closed-=Closed;
        if(pool!=null)pool.FrameArrived-=OnFrame;
        session?.Dispose();
        pool?.Dispose();
        bridge?.Dispose();
        stage?.Dispose();
        context?.Dispose();
        device?.Dispose();
        Current.Dispose(); Presentation.Dispose();
    }
}
