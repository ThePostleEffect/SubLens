using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using SubLens;
class Check
{
    internal static Bitmap Caption(string text,string font="Arial",int size=34,int w=1080,int h=120,bool yellow=false)
    {
        var b = new Bitmap(w,h,PixelFormat.Format24bppRgb);
        using var g=Graphics.FromImage(b);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var backdrop = new LinearGradientBrush(new Point(0,0),new Point(750,200),Color.FromArgb(25,16,48),Color.FromArgb(163,123,96));
        g.FillRectangle(backdrop,0,0,w,h);
        for(int i=0;i<12;i++) g.FillEllipse(i%2==0?Brushes.DarkSlateGray:Brushes.CadetBlue, 103*i-80, h-25-i*5,167,125);
        using var path=new GraphicsPath();
        using var family=new FontFamily(font);
        using var format=new StringFormat(){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
        path.AddString(text,family,0,size,new RectangleF(0,0,w,h),format);
        using var pen=new Pen(Color.Black,4) {LineJoin=LineJoin.Round}; g.DrawPath(pen,path);
        g.FillPath(yellow?Brushes.Yellow:Brushes.White,path);
        return b;
    }
    [STAThread]
    static void Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        if(args.Length==2 && args[0]=="--motion"){Motion.Run(args[1]);return;}
        if(Array.Exists(args,a=>a=="--lens")){LensCheck.Run();return;}
        if(args.Length==2 && args[0]=="--release"){ReleaseCheck.Test(args[1]);return;}
        if(Array.Exists(args,a=>a=="--stress")) {Stress.Test().GetAwaiter().GetResult();return;}
        if(Array.Exists(args,a=>a=="--pixel")){PixelProbe.Test();return;}
        if(Array.Exists(args,a=>a=="--isolated")){Isolated.Run();return;}
        if(Array.Exists(args,a=>a=="--visual")){Visual.Render();return;}
        using var reader=new SubtitleReader();
        var translator=new LocalTranslator();
        translator.Connect(default).GetAwaiter().GetResult();
        var warm = translator.Warm(default);
        var sw = Stopwatch.StartNew();
        foreach (var (lang, text, font) in new[]{
            ("Spanish","¿Dónde está la estación de tren?","Arial"),
            ("Spanish","¿Dónde está la estación de tren?","Arial"),
            ("French","Je ne comprends pas.\nTu peux répéter ?","Segoe UI"),
            ("German","Der letzte Zug fährt um zehn Uhr.","Arial"),
            ("Japanese","明日、駅で会いましょう。","Yu Gothic"),
            ("Chinese (Simplified)","我们明天早上出发。","Microsoft YaHei"),
            ("Korean","내일 다시 만나요.","Malgun Gothic"),
            ("Russian","Где находится вокзал?","Arial"),
            ("Arabic","أين تقع محطة القطار؟","Arial"),
            ("Italian","Non lo so.","Arial"),
            ("English","What time does the train leave?","Arial"),
            ("English","","Arial")})
        {
            using var b = Caption(text,font);
            foreach(var source in new[] { Language.Auto,Language.Find(lang) })
            {
                sw.Restart();
                var read=reader.Read(b,source);
                long ms=sw.ElapsedMilliseconds;
                var target = Language.Find(lang == "English" ? "Spanish":"English");
                string translation="";
                if (source==Language.Auto && read.Text.Length>0 && !Array.Exists(args,a=>a=="--ocr"))
                {
                    warm.GetAwaiter().GetResult();sw.Restart();
                    translation=translator.Translate(read.Text,source,target,default).GetAwaiter().GetResult();
                    translation+=" ["+sw.ElapsedMilliseconds+"ms]";
                }
                Console.WriteLine($"{source,-14} {read.Used,-11} {ms,5}ms  {read.Confidence:F3}  {read.Text}   {translation}");
            }
        }
    }
}
