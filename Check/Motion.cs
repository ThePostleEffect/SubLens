using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using SubLens;

static class Motion
{
    // Both panels are synthetic. The lower panel uses live model output and the
    // production compositor. ffmpeg only encodes the resulting sequence of frames.
    const int W=1120,H=344,Fps=30;
    const int Total=H*2+4;
    static readonly Rectangle Anchor=new(0,238,W,52);
    static readonly ScanBand Band=ScanBand.Around(Anchor,new Rectangle(0,0,W,900));
    static readonly Rectangle BandPx=Band.Area;
    sealed record State(Repair? Model,string Answer);
    static State cue=new(null,"");
    static readonly Stopwatch time=new();
    static Bitmap Background()
    {
        var vista=new Vista();
        var dims=new System.Windows.Size(1368,461);
        vista.Measure(dims);
        vista.Arrange(new System.Windows.Rect(dims));
        vista.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)dims.Width,(int)dims.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(vista);
        using var mem=new MemoryStream();
        var enc=new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(mem);
        mem.Position=0;
        using var content=Image.FromStream(mem);
        return new Bitmap(content);
    }
    static Bitmap Shot(Bitmap backdrop,double sec,int y0,int height)
    {
        var bmp=new Bitmap(W,height,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(bmp);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int xpan=(int)Math.Round(sec*10)+65;
        g.DrawImageUnscaled(backdrop,-xpan,-27-y0);
        string words=sec switch{
            >=.65 and <3.35 => "¿Ves las montañas?",
            >=3.82 and <7.6 => "El sol ya se está poniendo.\nTenemos que volver a casa.",
            >=8.02 and <10.6 => "Volveremos mañana.",
            _=>""
        };
        if(words.Length==0)return bmp;
        int blue=sec<3.8?255:sec<7.6?25:Math.Clamp((int)((sec-8)*144),0,255);
        using var fill=new SolidBrush(Color.FromArgb(255,249,blue));
        using var path=new GraphicsPath();using var family=new FontFamily("Arial");
        using var format=new StringFormat(){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
        int cy=263-(words.Contains('\n')?24:0);
        path.AddString(words,family,0,40,new RectangleF(0,cy-80-y0,W,160),format);
        using var pen=new Pen(Color.FromArgb(8,8,12),4){LineJoin=LineJoin.Round};
        g.DrawPath(pen,path);g.FillPath(fill,path);
        return bmp;
    }
    static void Tag(Graphics g,int y,string label,Color accent)
    {
        using var bg=new SolidBrush(Color.FromArgb(205,17,17,36));
        using var ink=new SolidBrush(accent);
        using var font=new Font("Segoe UI Semibold",18,FontStyle.Regular,GraphicsUnit.Pixel);
        int length=(int)g.MeasureString(label,font).Width+43;
        using var path=new GraphicsPath();
        path.AddRoundedRectangle(new Rectangle(22,y+20,length,38),new Size(8,8));
        g.FillPath(bg,path);
        g.FillEllipse(ink,36,y+35,9,9);
        g.DrawString(label,font,Brushes.White,53,y+26);
    }
    public static void Run(string destination)
    {
        using var scene=Background();
        using var ocrScene=new Bitmap(scene);
        using var ocr=new SubtitleReader();
        var translator=new LocalTranslator();
        translator.Connect(default).GetAwaiter().GetResult();
        var warm=translator.Warm(default);
        using(var starter=Shot(ocrScene,1.0,BandPx.Top,BandPx.Height))
            ocr.Read(starter,Language.Auto,Band.Anchor);
        warm.GetAwaiter().GetResult();
        var target=Language.Find("English");
        using var cts=new CancellationTokenSource();
        using var board=new Bitmap(W,Total,PixelFormat.Format32bppRgb);
        using var bg=Graphics.FromImage(board);
        using var compose=new Compositor(BandPx.Size);
        using var clipped=new Bitmap(W,BandPx.Height,PixelFormat.Format32bppRgb);
        using var patch=new Bitmap(W,BandPx.Height,PixelFormat.Format32bppRgb);
        using var stream=new Process
        {
            StartInfo=new ProcessStartInfo("ffmpeg.exe") { CreateNoWindow=true, UseShellExecute=false, RedirectStandardInput=true,
                Arguments=$"-y -v error -f rawvideo -pix_fmt bgr0 -s {W}x{Total} -r {Fps} -i pipe:0 -an -c:v libx264 -preset veryfast -threads 4 -crf 15 -pix_fmt yuv420p -movflags +faststart \"{destination}\"" }
        };
        stream.Start();
        var bytes=new byte[W*Total*4];
        int[] layer=new int[W*BandPx.Height],original=new int[layer.Length];
        int translated=0;
        Task observer=Task.Run(async ()=>{
            Repair? model=null;
            Bitmap? sample=null;
            ClearFrame? clear=null;
            int gaps=0;
            var watch=new Watch((text,ct)=>translator.Translate(text,Language.Auto,target,ct),answer=>{
                Volatile.Write(ref cue,new State(answer.Length>0?model:null,answer));
                if(!string.IsNullOrWhiteSpace(answer))translated++;
                Console.WriteLine($"at {time.Elapsed.TotalSeconds:F2}s => {answer}");
            },reading=>{
                Console.WriteLine($"at {time.Elapsed.TotalSeconds:F2}s {reading.Text}");
                model=Repair.Build(sample!,reading,clear);
            });
            try {
                await watch.Run(()=>{
                    sample?.Dispose();
                    sample=Shot(ocrScene,time.Elapsed.TotalSeconds,BandPx.Top,BandPx.Height);
                    var r=ocr.Read(sample,Language.Auto,Band.Anchor);
                    if(r.Text.Length>0 || ocr.HadDetections)gaps=0;
                    else if(++gaps>=2)clear=new ClearFrame(sample);
                    return r;
                },cts.Token);
            }
            catch(OperationCanceledException){}
            finally{sample?.Dispose();}
        });
        time.Restart();
        State? prev=null;Lettering? ink=null;
        bg.SmoothingMode=SmoothingMode.AntiAlias;
        bg.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        bg.Clear(Color.FromArgb(20,19,40));
        for(int i=0;i<Fps*11;i++)
        {
            int delay=(int)(i*1000.0/Fps-time.Elapsed.TotalMilliseconds);
            if(delay>0)Thread.Sleep(delay);
            using var picture=Shot(scene,i/(double)Fps,0,H);
            bg.DrawImageUnscaled(picture,0,0);
            bg.DrawImageUnscaled(picture,0,H+4);
            var local=Volatile.Read(ref cue);
            if(local.Model!=null)
            {
                if(!ReferenceEquals(local,prev)) ink=new Lettering(local.Answer,BandPx.Size,local.Model,new Settings());
                using(var g=Graphics.FromImage(clipped))g.DrawImageUnscaled(picture,0,-BandPx.Y);
                if(compose.Draw(clipped,local.Model,ink!))
                {
                    Pixels.Read(compose.Layer,layer);Pixels.Read(clipped,original);
                    for(int p=0;p<layer.Length;p++)
                        if((layer[p]&0xffffff)==Repair.Key)layer[p]=original[p];
                    Pixels.Write(patch,layer);bg.DrawImageUnscaled(patch,0,H+4+BandPx.Y);
                }
            }
            prev=local;
            Tag(bg,0,"Original  /  Spanish",Color.FromArgb(248,190,125));
            Tag(bg,H+4,"SubLens  /  English",Color.FromArgb(148,247,208));
            var data=board.LockBits(new Rectangle(0,0,W,Total),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{System.Runtime.InteropServices.Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}
            finally{board.UnlockBits(data);}
            stream.StandardInput.BaseStream.Write(bytes);
        }
        cts.Cancel();observer.GetAwaiter().GetResult();stream.StandardInput.Close();stream.WaitForExit();
        Console.WriteLine($"11 s comparison generated in {time.Elapsed.TotalSeconds:F2}s");
        if(translated<3 || stream.ExitCode!=0)throw new Exception("Demo did not complete.");
    }
}
