using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using RectPx = System.Drawing.Rectangle;
using Lang = SubLens.Language;

namespace SubLens;

public partial class Studio : Window
{
    readonly LocalTranslator translator = new();
    readonly SemaphoreSlim readerLock = new(1,1);
    readonly CancellationTokenSource lifetime = new();
    readonly RadioButton[] sizes;
    readonly bool savePreferences;
    Settings settings;
    Task? ready;
    SubtitleReader? reader;
    PickSession? picker;
    Captions? overlay;
    RectPx? region;
    CancellationTokenSource? watch;
    IntPtr handle;
    bool shortcut, closing, connecting;
    string StopTip => shortcut ? "Ctrl + Alt + S to stop" : "Open SubLens from the taskbar to stop";

    public Studio() : this(Settings.Load(),true) { }
    internal Studio(Settings s, bool persist=false)
    {
        InitializeComponent();
        savePreferences=persist;
        sizes = [Small, Medium, Large];
        settings=s;
        SourcePick.ItemsSource=Lang.List.Prepend(Lang.Auto).ToArray();
        TargetPick.ItemsSource=Lang.List;
        SourcePick.SelectedItem=Lang.Find(s.From);
        TargetPick.SelectedItem=Lang.Find(s.To);
        sizes[s.Size].IsChecked=true;
        SourcePick.SelectionChanged+=Changed; TargetPick.SelectionChanged+=Changed;
        foreach (var button in sizes) button.Checked+=Changed;
        PreviewLine();
        Minimize.Click+=(_,_)=>WindowState=WindowState.Minimized;
        Quit.Click+=(_,_)=>Close();
        Retry.Click+=(_,_)=>Connect();
        Start.Click+=(_,_)=>StartWatching(false);
        Reselect.Click+=(_,_)=>StartWatching(true);
        SourceInitialized+=(_,_)=>{
            handle=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(Hook);
        };
        Loaded+=(_,_)=>Connect();
        StateChanged+=(_,_)=>{
            if (WindowState==WindowState.Normal && (watch!=null || picker!=null)) Pause(false);
        };
        Closing+=(_,_)=>{
            closing=true; lifetime.Cancel(); Pause(false); if(savePreferences && settings!=s) settings.Save();
        };
    }

    void Changed(object sender, RoutedEventArgs e)
    {
        if (TargetPick.SelectedItem is not Lang to || SourcePick.SelectedItem is not Lang from) return;
        int size=Array.FindIndex(sizes,b=>b.IsChecked==true);
        settings=new(from.Name, to.Name, Math.Max(size,0));
        PreviewLine();
    }
    void PreviewLine()
    {
        var target=Lang.Find(settings.To);
        Output.Text=target.Sample;
        Output.FlowDirection=target.RightToLeft?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
        Output.FontSize=new[]{16,20,25}[settings.Size];
    }

    void SetStatus(string label, string color)
    {
        Status.Text=label;Light.Fill=Native.Color(color);
    }
    void RefreshButtons()
    {
        bool can = !connecting && ready!=null && !ready.IsFaulted && !ready.IsCanceled;
        Start.IsEnabled=Reselect.IsEnabled=can;
        Reselect.Visibility=region.HasValue?Visibility.Visible:Visibility.Collapsed;
        ActionText.Text=region.HasValue?"Resume translation":"Select subtitle area";
        HowTo.Text=region.HasValue ? "Paused. Choose New area if the movie has moved." :
            "Drag across the subtitles. Press Ctrl + Alt + S to pause.";
    }
    void Report(string detail)
    {
        Alert.Visibility=Visibility.Visible;
        Detail.Text=detail;
        SetStatus("Check setup","#FFCB93");
        RefreshButtons();
    }
    async void Connect()
    {
        if(connecting || closing) return;
        connecting=true;
        Alert.Visibility=Visibility.Collapsed;
        SetStatus("Connecting","#ECC88D");
        RefreshButtons();
        try
        {
            var ct = lifetime.Token;
            await translator.Connect(ct);
            var selected=Lang.Find(settings.From);
            ready=Task.WhenAll(translator.Warm(ct),Task.Run(async ()=>{
                await readerLock.WaitAsync(ct);
                try
                {
                    reader??=new SubtitleReader();
                    reader.Prepare(selected.Script);
                    using var sample=new System.Drawing.Bitmap(640,72,System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                    using(var g=System.Drawing.Graphics.FromImage(sample))
                    using(var font=new System.Drawing.Font("Arial",23))
                        g.DrawString("SubLens",font,System.Drawing.Brushes.White,243,13);
                    reader.Read(sample,selected);
                }
                finally {readerLock.Release();}
            },ct));
            SetStatus("Warming up","#ECC88D");
            connecting=false;
            RefreshButtons();
            await ready;
            if (closing) return;
            SetStatus("On this PC","#74E0BF");
            Status.ToolTip="Local translation with "+translator.Model+" in Ollama.";
        }
        catch (Exception e)
        {
            connecting=false;
            if (closing) return;
            ready=null;
            Pause(watch!=null || picker!=null);
            Report(e is InvalidOperationException ? e.Message :
                "Start Ollama for Windows and click Retry. For a first install, get Ollama from ollama.com/download.");
        }
    }

    void StartWatching(bool newArea)
    {
        if(closing || !Start.IsEnabled || watch!=null || picker!=null) return;
        if(region.HasValue && !Screen.AllScreens.Any(s=>s.Bounds.Contains(region.Value)))
            region=null;
        if(savePreferences) settings.Save();
        Alert.Visibility=Visibility.Collapsed;
        shortcut=Native.RegisterHotKey(handle,Native.Hotkey,0x4003,0x53);
        WindowState=WindowState.Minimized;
        if(!newArea && region.HasValue) BeginWatch(region.Value);
        else
        {
            picker=new PickSession(rect=>{
                picker=null;
                if (closing) return;
                if (rect.HasValue) BeginWatch(rect.Value); else Pause(true);
            });
            try { picker.Begin(); }
            catch (Exception) { Pause(true); Report("Couldn’t open the selection tool. Check the display and try again."); }
        }
    }

    async void BeginWatch(RectPx bounds)
    {
        region=bounds;
        var token=new CancellationTokenSource();
        watch=token;
        var ct=token.Token;
        var chosen=settings;
        var from=Lang.Find(chosen.From); var to=Lang.Find(chosen.To);
        try
        {
            var band=ScanBand.Around(bounds,Screen.FromRectangle(bounds).Bounds);
            // Let the picker HWND disappear before resolving the movie under its center.
            await Task.Delay(135,ct);
            var target=MovieWindow.Find(bounds);
            using var area=new MovieSource(target,band.Area);
            overlay=new Captions(band.Area, chosen);
            overlay.FrameProvider=area.ForDisplay;
            overlay.Open();
            if(!ready!.IsCompletedSuccessfully) overlay.Write("Warming up    ·    " + StopTip,12000);
            await ready.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            await Task.Run(async ()=>{
                await readerLock.WaitAsync(ct);
                try
                {
                    reader??=new SubtitleReader();
                    reader.Prepare(from.Script);
                    ct.ThrowIfCancellationRequested();
                    await area.Start(ct);
                    Repair? map=null;
                    ClearFrame? clear=null;
                    int empty=0;
                    var loop=new Watch((line,t)=>translator.Translate(line,from,to,t), value=>{
                        var selected=map;
                        if(value.Length==0)map=null;
                        Dispatcher.InvokeAsync(()=>{ if(watch==token) overlay!.Write(selected==null?"":value,0,selected); });
                    },r=>map=Repair.Build(area.Current,r,clear));
                    await Dispatcher.InvokeAsync(()=>{if(watch==token) overlay!.Write("Reading subtitles    ·    "+StopTip,2900);});
                    long began=Environment.TickCount64;
                    bool first=false, hinted=false;
                    int guard=0;
                    await loop.Run(()=>{
                        ct.ThrowIfCancellationRequested();
                        if(guard++%10==0 && !Screen.AllScreens.Any(s=>s.Bounds.Contains(bounds)))
                            throw new Win32Exception("Screen disconnected");
                        Reading r=reader.Read(area.Read(),from,band.Anchor);
                        if(r.Text.Length>0 || reader.HadDetections)empty=0;
                        else if(++empty>=2)clear=new ClearFrame(area.Current);
                        first|=r.Text.Length>0;
                        if(!first && !hinted && Environment.TickCount64-began>9000)
                        {
                            hinted=true;
                            Dispatcher.InvokeAsync(()=>{if(watch==token) overlay!.Write("No subtitles found yet    ·    "+StopTip,4500);});
                        }
                        return r;
                    },ct);
                }
                finally {reader?.ClearPixels();readerLock.Release();}
            },ct);
        }
        catch (Exception e)
        {
            if (watch!=token || closing || ct.IsCancellationRequested) return;
            Pause(true);
            Report(e switch {
                Win32Exception => "Windows couldn’t capture this area. Try selecting the subtitles in a windowed player.",
                MovieUnavailable => e.Message,
                NotSupportedException => "Window capture requires a supported Windows desktop session.",
                HttpRequestException or OperationCanceledException => "The local translator stopped responding. Check Ollama, then retry.",
                InvalidDataException => e.Message,
                _ => "Couldn’t read this area. Choose New area and select just the subtitle lines."
            });
        }
        finally {token.Dispose();}
    }

    void Pause(bool restore)
    {
        if (shortcut) { Native.UnregisterHotKey(handle,Native.Hotkey); shortcut=false; }
        watch?.Cancel(); watch=null;
        overlay?.Close();overlay=null;
        if (picker!=null)
        {
            var p=picker; picker=null; p.Finish(null);
        }
        if(closing)return;
        RefreshButtons();
        if(restore){ WindowState=WindowState.Normal; Activate(); }
    }
    IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if(message==0x0312 && wParam==(IntPtr)Native.Hotkey)
        {
            handled=true;
            Dispatcher.BeginInvoke(()=>Pause(true));
        }
        return IntPtr.Zero;
    }
}
