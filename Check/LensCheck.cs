using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using SubLens;

static class LensCheck
{
    public static Bitmap Film(string line,int offset=0,bool yellow=false,bool quiet=false,int w=930,int h=165,int px=34)
    {
        using var original=Check.Caption("",w:w,h:h);
        var b=new Bitmap(w,h,PixelFormat.Format24bppRgb);
        using var g=Graphics.FromImage(b);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var sky=new LinearGradientBrush(new Point(0,0),new Point(w,30),Color.FromArgb(23,42,91),Color.FromArgb(244,161,97));
        g.FillRectangle(sky,0,0,w,h);
        using var water=new LinearGradientBrush(new Point(0,60),new Point(40,h),Color.FromArgb(167,118,159),Color.FromArgb(21,47,75));
        g.FillRectangle(water,0,91,w,h);
        g.FillEllipse(Brushes.Bisque,w-204+offset,12,53,53);
        var rng=new Random(88);
        for(int j=0;j<145;j++)
        {
            int x=rng.Next(w),y=rng.Next(94,h);
            using var pale=new SolidBrush(Color.FromArgb(60,207,162,160));
            g.FillRectangle(pale,(x+offset)%w,y,rng.Next(5,60),1);
        }
        using var mountains=new SolidBrush(Color.FromArgb(72,62,99));
        g.FillPolygon(mountains,[new Point(-25+offset,22),new Point(w/5+offset,70),new Point(w/3+offset,57),new Point(w/2+offset,94),new Point(0,100)]);
        using var island=new SolidBrush(Color.FromArgb(35,42,70));
        g.FillPolygon(island,[new Point(0,54),new Point(w/6+offset,88),new Point(w/5+offset,112),new Point(w/2+offset,140),new Point(0,h)]);
        g.FillPolygon(island,[new Point(w,34),new Point(w-119+offset,69),new Point(w-289+offset,115),new Point(w+10,107)]);
        if(quiet)g.Clear(Color.FromArgb(10,12,13));
        if(line.Length==0)return b;
        using var path=new GraphicsPath();
        using var family=new FontFamily("Arial");
        using var format=new StringFormat(){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
        int lift=line.Contains('\n')?px*6/10:0;
        path.AddString(line,family,0,px,new RectangleF(0,20-lift,w,h),format);
        using var pen=new Pen(Color.FromArgb(13,10,9),Math.Max(2,px*.122f)) {LineJoin=LineJoin.Round};g.DrawPath(pen,path);
        g.FillPath(yellow?Brushes.Yellow:Brushes.White,path);
        return b;
    }
    static void Require(bool pass,string name)
    {
        if(!pass)throw new Exception(name);
        Console.WriteLine(" OK "+name);
    }
    public static void Run()
    {
        using var reader=new SubtitleReader();
        var sample=new Rectangle(60,78,930,44);
        var area=ScanBand.Around(sample,new Rectangle(0,0,1600,900));
        Console.WriteLine(area);
        var anchor=new Rectangle(0,81,930,44);
        using var card=new Bitmap(930,165*6);
        using var canvas=Graphics.FromImage(card);
        int test=0;
        foreach(var (input,output,yellow) in new[]{
            ("¿Dónde está la estación de tren?","Where is the train station?",false),
            ("Ahora tenemos que irnos.\nVolveremos mañana.","We have to go now. We’ll come back tomorrow.",true),
            ("Hasta mañana.","I will see you at the station tomorrow morning before the first train leaves.",false)})
        {
            using var frame=Film(input,0,yellow);
            using var other=Film(input,38,yellow);
            using var clean=Film("");
            var r=reader.Read(frame,Language.Auto,anchor);
            Console.WriteLine($"{r.Text} {string.Join(";",r.Rows??[])}");
            Require(r.Rows?.Length==input.Split('\n').Length,"correct number of detected rows");
            var watch=Stopwatch.StartNew();
            var plan=Repair.Build(frame,r)!;
            Console.WriteLine("ink "+string.Join(";",plan.Lines)+" "+string.Join(";",plan.Inks)+$" {plan.Count} pixels @ {plan.Em:f2}px, bold={plan.Bold} ({watch.ElapsedMilliseconds}ms)");
            var type=new Lettering(output,frame.Size,plan,new Settings());
            Console.WriteLine("layout "+string.Join(";",type.Bounds)+" "+type.FontSize+"px  "+string.Join("/",type.TextLines));
            Require(type.Bounds.All(b=>new Rectangle(Point.Empty,frame.Size).Contains(b)),"glyphs fit");
            Require(type.Bounds.Count==(test==0?1:2),"automatic line wrapping");
            using var c=new Compositor(frame.Size);
            var empty=new Lettering("",frame.Size,plan,new Settings());
            Require(c.Draw(frame,plan,empty),"same cue is live");
            int[] real=new int[930*165],orig=new int[real.Length],p=new int[real.Length],result=new int[real.Length];
            Pixels.Read(frame,orig);Pixels.Read(clean,real);Pixels.Read(c.Layer,p);
            int covered=0,n=0,err=0,unchanged=0;
            for(int i=0;i<p.Length;i++){
                var draw=p[i]&0xffffff;
                if(draw==Repair.Key)unchanged++;
                if(Pixels.Delta(orig[i],real[i])>60){n++; if(draw!=Repair.Key)covered++;err+=Pixels.Delta(draw==Repair.Key?orig[i]:draw,real[i]);}
            }
            Console.WriteLine($"{100.0*covered/n:F2}% original high-contrast pixels repaired, mean max color error {(double)err/n:F2}, {100.0*unchanged/p.Length:F2}% transparent before lettering.");
            Require(covered>=n*.98,"original ink removed");
            Require(c.Draw(frame,plan,type),"render translation");
            Pixels.Read(c.Layer,result);
            for(int i=0;i<result.Length;i++) if((result[i]&0xffffff)==Repair.Key)result[i]=orig[i];
            using var composed=new Bitmap(930,165,PixelFormat.Format32bppRgb);
            Pixels.Write(composed,result);
            canvas.DrawImageUnscaled(frame,0,test*330);canvas.DrawImageUnscaled(composed,0,test*330+165);
            card.Save("sample.png",ImageFormat.Png);
            Require(c.Draw(other,plan,empty),"ink survives background motion");
            Pixels.Read(c.Layer,result);
            Require(result.Where((v,i)=>(v&0xffffff)!=(p[i]&0xffffff)).Count()>100,"patch tracks moving colors");
            Require(!c.Draw(clean,plan,type),"blank frame drops stale caption");
            var temporal=Repair.Build(frame,r,new ClearFrame(clean))!;
            Require(c.Draw(frame,temporal,empty),"recent clean frame accepted");
            Pixels.Read(c.Layer,result);
            int residual=0;
            for(int i=0;i<result.Length;i++)
                if((result[i]&0xffffff)!=Repair.Key)residual+=Pixels.Delta(result[i],real[i]);
            Console.WriteLine($"Clean-reference residual {residual}");
            Require(residual==0,"exact recovery with a matching clear frame");
            using var different=Film(input,0,!yellow);
            Require(c.Draw(different,temporal,type),"change in source ink color");
            Pixels.Read(c.Layer,result);
            int tint=result.Count(v=>(v&0xffffff)!=Repair.Key && ((v>>16)&255)>230 && ((v>>8)&255)>230 && (yellow?(v&255)>230:(v&255)<40));
            Require(tint>150,"translated ink follows new color");
            using var afterCut=Film(input,0,yellow,true);
            Require(c.Draw(afterCut,temporal,empty),"same cue across a cut");
            Pixels.Read(c.Layer,result);
            Require(result.Where(p=>(p&0xffffff)!=Repair.Key).Average(p=>Pixels.Luma(p))<20,"old scenery rejected");
            watch.Restart();
            for(int k=0;k<80;k++)c.Draw(k%2==0?other:frame,temporal,type);
            Console.WriteLine($"per frame repair, lettering and bitmap output {watch.Elapsed.TotalMilliseconds/80:F2}ms");
            test++;
        }
    }
}
