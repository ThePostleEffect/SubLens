using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SubLens;

internal sealed class Lettering
{
    readonly record struct Dot(int Offset, int Row, int Ratio, int Alpha);
    readonly List<Dot> marks=[];
    public readonly List<Rectangle> Bounds=[];
    public float FontSize {get;private set;}
    public string[] TextLines {get;private set;}=[];
    static int Mix(int under,int over,int amount)
    {
        if(amount==255)return over & 0xffffff;
        int back=256-amount;
        return (((((under&0xff00ff)*back)+((over&0xff00ff)*amount))>>8)&0xff00ff)
             | (((((under&0xff00)*back)+((over&0xff00)*amount))>>8)&0xff00);
    }
    public void Paint(int[] scene, int[] destination,ReadOnlySpan<int> colors)
    {
        Span<int> lut=stackalloc int[colors.Length*256];
        for(int j=0;j<colors.Length;j++)
        {
            int outline=Pixels.Luma(colors[j])<95?0xffffff:0x050509;
            for(int i=0;i<256;i++)lut[j*256+i]=Mix(outline,colors[j],i);
        }
        foreach(var p in marks)
            destination[p.Offset]=Mix(scene[p.Offset],lut[p.Row*256+p.Ratio],p.Alpha);
    }
    internal Lettering(string text,Size size,Repair? plan,Settings settings,bool hint=false)
    {
        if(string.IsNullOrWhiteSpace(text))return;
        text=text.Trim();
        int w=size.Width,h=size.Height;
        bool rtl=!hint && Language.Find(settings.To).RightToLeft;
        var rows=plan?.Lines??[new Rectangle(0,h/2-9,w,18)];
        float em=hint ? 16 : (plan?.Em??Math.Clamp(h*.28f,16,35))*(settings.Size switch {0=>.83f,2=>1.22f,_=>1f});
        var anchor=rows[^1];
        int longest=Array.IndexOf(rows,rows.MaxBy(r=>r.Width));
        int center=rows[longest].X+rows[longest].Width/2;
        int lineStep=rows.Length>1?(int)Math.Round(((anchor.Top+anchor.Bottom)-(rows[0].Top+rows[0].Bottom))*.5/(rows.Length-1)):0;
        string face=plan?.Bold==true?"Segoe UI Semibold":"Arial";
        var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
        if(rtl)flags|=TextFormatFlags.RightToLeft;
        using var bm=new Bitmap(2,2,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(bm);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        int[] split=StringInfo.ParseCombiningCharacters(text);
        int n=Math.Min(4,Math.Max(2,rows.Length));
        int avail=Math.Max(1,w-Math.Max(12,(int)(em*.65)));
        float start=Math.Min(em,Math.Max(9,h*.9f));
        for(int px=Math.Max(7,(int)Math.Round(start));px>=7;px--)
        {
            using var font=new Font(face,px,FontStyle.Regular,GraphicsUnit.Pixel);
            int Width(string str)=> TextRenderer.MeasureText(g,str,font,new Size(100000,500),flags).Width;
            int total=Width(text);
            int target=Math.Max(1,(int)Math.Ceiling(total/(float)avail));
            if(!hint && rows.Length>=2 && total>Math.Max(3.4*px,rows[longest].Width*.77) && split.Length>5)
                target=Math.Max(target,Math.Min(3,rows.Length));
            if(target>n && px>7)continue;
            List<string> chunks=[];
            if(text.Contains('\n')) chunks.AddRange(text.Split('\n',StringSplitOptions.RemoveEmptyEntries));
            else if(target==1)chunks.Add(text);
            else
            {
                // Prefer balanced, complete phrases. For writing systems without spaces
                // split on grapheme boundaries so combined characters stay intact.
                int offset=0;
                for(int j=target;j>1;j--)
                {
                    string rest=text[offset..];
                    double intended=(double)Width(rest)/j;
                    double bestCost=double.MaxValue;
                    int best=0;
                    foreach(int ix in split)
                    {
                        if(ix<=offset || ix>=text.Length || char.IsWhiteSpace(text[ix]))continue;
                        bool gap=char.IsWhiteSpace(text[ix-1]);
                        bool cjk=text[ix]>=0x2E80 || text[ix-1]>=0x2E80;
                        if(!gap && !cjk && ix<text.Length-1 && rest.Contains(' '))continue;
                        var part=text[offset..ix].Trim();
                        int length=Width(part);
                        if(length>avail && best!=0)break;
                        double cost=Math.Abs(intended-length)+(length>avail?avail*4:0);
                        if("，。？！、,!?.…:".Contains(text[ix]))cost+=px*3;
                        if(part.Length>0 && ",;.!?，。！".Contains(part[^1]))cost-=px*1.6;
                        if(cost<bestCost && part.Length>0){bestCost=cost;best=ix;}
                    }
                    if(best<=offset)break;
                    chunks.Add(text[offset..best].Trim());
                    offset=best;
                }
                chunks.Add(text[offset..].Trim());
            }
            int advance=(lineStep>px*.96 && lineStep<px*1.42)?lineStep:(int)Math.Round(px*1.17);
            int padding=Math.Max(2,(int)Math.Ceiling(px*.082)+1);
            if(px>7 && (chunks.Any(t=>Width(t)>avail) || (chunks.Count-1)*advance+px+2*padding>h))continue;
            TextLines=chunks.ToArray();
            FontSize=px;
            int bottom=anchor.Top+anchor.Height/2;
            int margin=(int)Math.Ceiling(px*.49)+padding;
            int first=Math.Clamp(bottom-(chunks.Count-1)*advance,Math.Min(margin,h/2),Math.Max(Math.Min(margin,h/2),h-margin-(chunks.Count-1)*advance));
            for(int j=0;j<chunks.Count;j++)
            {
                int row=Math.Clamp(rows.Length-chunks.Count+j,0,rows.Length-1);
                Stamp(chunks[j],font,flags,center,first+advance*j,row,size,Width(chunks[j]));
            }
            break;
        }
    }
    void Stamp(string line,Font font,TextFormatFlags flags,int center,int mid,int row,Size canvas,int measured)
    {
        int px=(int)font.Size;
        int w=Math.Max(8,Math.Min(canvas.Width+2*px,measured+2*px)),h=3*px;
        int scale=px<26?3:px<90?2:1;
        using var bmp=new Bitmap(w*scale,h*scale,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            using var large=new Font(font.FontFamily,px*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            TextRenderer.DrawText(g,line,large,new Rectangle(0,0,bmp.Width,bmp.Height),Color.White,Color.Black,
                flags|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
        int[] letters=new int[w*h];
        int[] samples=new int[bmp.Width*bmp.Height];
        Pixels.Read(bmp,samples);
        int minX=w,maxX=0,minY=h,maxY=0;
        int radius=Math.Max(1,(int)Math.Round(px*.049));
        int[] edge=new int[w*h];
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=y*w+x,a=0;
            for(int sy=0;sy<scale;sy++)
            for(int sx=0;sx<scale;sx++)
                a+=Pixels.Luma(samples[(y*scale+sy)*bmp.Width+x*scale+sx]);
            a=(a+scale*scale/2)/(scale*scale);
            letters[i]=a;
            if(a<4)continue;
            minX=Math.Min(x,minX);maxX=Math.Max(x,maxX);minY=Math.Min(y,minY);maxY=Math.Max(y,maxY);
            for(int dy=-radius;dy<=radius;dy++)
            for(int dx=-radius;dx<=radius;dx++)
            {
                if(dy*dy+dx*dx>radius*radius+radius/2 || x+dx<0 || y+dy<0 || x+dx>=w || y+dy>=h)continue;
                int j=i+dx+w*dy;
                edge[j]=Math.Max(edge[j],a);
            }
        }
        if(maxX<minX || maxY<minY)return;
        int pad=radius+1;
        int xBase=Math.Clamp(center-(maxX-minX+1)/2,pad,Math.Max(pad,canvas.Width-pad-(maxX-minX+1)));
        int yBase=Math.Clamp(mid-(maxY-minY+1)/2,pad,Math.Max(pad,canvas.Height-pad-(maxY-minY+1)));
        Bounds.Add(new Rectangle(xBase,yBase,maxX-minX+1,maxY-minY+1));
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=y*w+x;
            int stroke=(edge[i]*245)/255;
            int core=letters[i],alpha=core+(stroke*(255-core)+127)/255;
            if(alpha<3)continue;
            int xx=x+xBase-minX,yy=y+yBase-minY;
            if(xx<0||xx>=canvas.Width||yy<0||yy>=canvas.Height)continue;
            marks.Add(new(yy*canvas.Width+xx,row,255*core/alpha,alpha));
        }
    }
}

// All unchanged pixels are color-key transparent. A live frame is sampled only for
// holes left by the original ink and anti-aliased edges of translated glyphs.
internal sealed class Compositor : IDisposable
{
    readonly int[] source,scene,temp,output;
    public readonly Bitmap Layer;
    public readonly Size Size;
    public Compositor(Size size)
    {
        Size=size;
        Layer=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        source=new int[size.Width*size.Height];scene=new int[source.Length];temp=new int[source.Length];output=new int[source.Length];
    }
    public bool Draw(Bitmap? frame, Repair? plan, Lettering label)
    {
        Array.Fill(output,Repair.Key);
        if(frame!=null) Pixels.Read(frame,source);
        else Array.Clear(source);
        Span<int> colors=stackalloc int[plan?.Inks.Length??1];
        colors[0]=0xffffff;
        if(plan!=null && !plan.StillPresent(source,colors))
        {
            Pixels.Write(Layer,output);
            return false;
        }
        Array.Copy(source,scene,source.Length);
        if(plan!=null)
        {
            Array.Copy(source,temp,source.Length);
            plan.Rebuild(source,scene,temp);
            plan.CopyReplacement(scene,output);
        }
        label.Paint(scene,output,colors);
        Pixels.Write(Layer,output);
        return true;
    }
    public void Dispose()
    {
        Layer.Dispose();Array.Clear(source);Array.Clear(scene);Array.Clear(temp);Array.Clear(output);
    }
}
