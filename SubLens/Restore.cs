using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace SubLens;

internal static class Pixels
{
    public static void Read(Bitmap frame,int[] pixels)
    {
        var data=frame.LockBits(new Rectangle(0,0,frame.Width,frame.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try {Marshal.Copy(data.Scan0,pixels,0,frame.Width*frame.Height);}
        finally {frame.UnlockBits(data);}
    }
    public static void Write(Bitmap image,int[] pixels)
    {
        var data=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try {Marshal.Copy(pixels,0,data.Scan0,image.Height*image.Width);}
        finally {image.UnlockBits(data);}
    }
    public static int Luma(int p) => (54*((p>>16)&255)+183*((p>>8)&255)+19*(p&255))>>8;
    public static int Delta(int a,int b) => Math.Max(Math.Abs((a&255)-(b&255)),
        Math.Max(Math.Abs(((a>>8)&255)-((b>>8)&255)),Math.Abs(((a>>16)&255)-((b>>16)&255))));
}

internal sealed class Repair
{
    internal readonly Size Frame;
    internal readonly Rectangle[] Lines;
    internal readonly Color[] Inks;
    internal readonly float Em;
    internal readonly bool Bold;
    internal readonly int Count;
    readonly int[] indices;
    readonly int[] probes;
    readonly int[] expected;
    readonly int[] border;
    readonly int[] lineFor;
    readonly ClearFrame? reference;
    readonly int[] left,right,up,down;
    readonly int[] weights;
    // This value is used solely as the native layered-window transparency key.
    internal const int Key=0xfe00ff;
    Repair(Size frame,Rectangle[] rows,Color[] colors,float em,bool bold,byte[] mask,List<int> seeds,int[] rgb,ClearFrame? background)
    {
        Frame=frame; Lines=rows; Inks=colors; Em=em; Bold=bold;
        int w=Frame.Width, h=Frame.Height;
        int step=Math.Max(1,seeds.Count/256);
        probes=seeds.Where((_,i)=>i%step==0).ToArray();
        expected=probes.Select(i=>rgb[i]&0xffffff).ToArray();
        border=new int[probes.Length];lineFor=new int[probes.Length];
        int search=(int)Math.Clamp(Math.Ceiling(em*.15),3,15);
        for(int j=0;j<probes.Length;j++)
        {
            int p=probes[j],x=p%w,y=p/w;
            lineFor[j]=Math.Max(0,Array.FindIndex(rows,r=>r.Contains(x,y)));
            int max=-1;
            for(int offset=1;offset<=search;offset++)
            {
                void Consider(int q)
                {
                    int distance=Pixels.Delta(rgb[p],rgb[q]);
                    if(distance>max){max=distance;border[j]=q;}
                }
                if(x>=offset)Consider(p-offset);
                if(x+offset<w)Consider(p+offset);
                if(y>=offset)Consider(p-offset*w);
                if(y+offset<h)Consider(p+offset*w);
            }
        }
        int n=0;
        foreach(var b in mask) if(b>0)n++;
        Count=n;
        indices=new int[n];left=new int[n];right=new int[n];up=new int[n];down=new int[n];weights=new int[n];
        // Precompute taps once per subtitle. Only colors need to be resampled on each video frame.
        int k=0;
        for(int p=0;p<mask.Length;p++)
        {
            if(mask[p]==0) continue;
            int x=p%w, y=p/w;
            int l=p,r=p,t=p,b=p;
            while(l>p-x && mask[l]!=0)l--;
            while(r<p-x+w-1 && mask[r]!=0)r++;
            while(t>=w && mask[t]!=0)t-=w;
            while(b<(h-1)*w && mask[b]!=0)b+=w;
            double wl=Weight(l,p-l),wr=Weight(r,r-p),wt=Weight(t,(p-t)/w),wb=Weight(b,(b-p)/w);
            double Weight(int j,int dist) => mask[j]==0 ? 1.0/(dist*dist+3.0) : 0;
            double sum=wl+wr+wt+wb;
            if(sum==0)
            {
                // A tiny fully surrounded hole at a screen edge.
                int a=Math.Clamp(x-y,0,w-1),d=Math.Clamp(y-x,0,h-1);
                int idx=d*w+a;
                while(idx<mask.Length && mask[idx]!=0)idx+=w+1;
                if(idx>=mask.Length) idx=Array.IndexOf(mask,(byte)0);
                if(idx<0) idx=0;
                l=r=t=b=idx;wl=sum=1;
            }
            int u=(int)Math.Round(255*wl/sum);
            int v=Math.Min(255-u,(int)Math.Round(255*wr/sum));
            int q=Math.Min(255-u-v,(int)Math.Round(255*wt/sum));
            indices[k]=p;left[k]=l;right[k]=r;up[k]=t;down[k]=b;
            weights[k]=u | v<<8 | q<<16;
            k++;
        }
        if(background!=null && background.Size==frame)reference=background.WithMask(mask,indices);
    }

    // Detect the repeated high-contrast ink in each OCR line. The outline and antialiasing
    // are included in the repair stencil, while gaps between words remain transparent.
    public static Repair? Build(Bitmap image,Reading reading,ClearFrame? clear=null)
    {
        var rows=reading.Rows;
        if(rows==null||rows.Length==0)return null;
        int w=image.Width,h=image.Height;
        int[] rgb=new int[w*h]; Pixels.Read(image,rgb);
        var mask=new byte[rgb.Length];
        List<int> seeds=[];
        List<Rectangle> lines=[];
        List<Color> inks=[];
        List<float> sizes=[];
        int inkCount=0,inkArea=0;
        for(int line=0;line<rows.Length;line++)
        {
            var row=rows[line];
            var roi=Rectangle.Intersect(new(0,0,w,h),Rectangle.Inflate(row,Math.Max(2,row.Height/10),0));
            if(roi.Width<4 || roi.Height<4)continue;
            int radius=Math.Clamp((int)Math.Round(row.Height*.132),3,14);
            int[] bins=new int[4096];
            static int Bin(int p) => ((p>>12)&0xf00)|((p>>8)&0xf0)|((p>>4)&15);
            int Contrast(int x,int y,int p)
            {
                int i=y*w+x;
                int a=Pixels.Luma(rgb[i+Math.Min(radius,w-x-1)]);
                int b=Pixels.Luma(rgb[i-Math.Min(radius,x)]);
                int c=Pixels.Luma(rgb[i+w*Math.Min(radius,h-y-1)]);
                int d=Pixels.Luma(rgb[i-w*Math.Min(radius,y)]);
                return Math.Max(p-Math.Min(Math.Min(a,b),Math.Min(c,d)),Math.Max(Math.Max(a,b),Math.Max(c,d))-p);
            }
            for(int y=roi.Top;y<roi.Bottom;y++)
            for(int x=roi.Left;x<roi.Right;x++)
            {
                int p=rgb[y*w+x],l=Pixels.Luma(p);
                int edge=Contrast(x,y,l);
                if(edge<46)continue;
                int bright=Math.Max(p&255,Math.Max((p>>8)&255,(p>>16)&255));
                int score=bright>215 ? 8 : bright>150 ? 4 : 1;
                if(Math.Abs(y*2-roi.Top-roi.Bottom)<roi.Height*.65)score*=2;
                bins[Bin(p)]+=score*Math.Min(180,edge);
            }
            int key=Array.IndexOf(bins,bins.Max());
            int ink=((key&0xf00)<<12)|((key&0xf0)<<8)|((key&15)<<4)|0x080808;
            int minX=w,minY=h,maxX=-1,maxY=-1;
            List<int> rowSeeds=[];
            long red=0,green=0,blue=0;
            int samples=0;
            for(int y=roi.Top;y<roi.Bottom;y++)
            for(int x=roi.Left;x<roi.Right;x++)
            {
                int i=y*w+x,p=rgb[i],diff=Pixels.Delta(p,ink);
                if(diff>62 || Contrast(x,y,Pixels.Luma(p))<41)continue;
                rowSeeds.Add(i);
                if(diff<=18)
                {
                    red+=(p>>16)&255;green+=(p>>8)&255;blue+=p&255;samples++;
                }
                minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);
                minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
            }
            if(samples<4 || rowSeeds.Count<Math.Max(6,roi.Width/7)) continue;
            var fill=Color.FromArgb((int)(red/samples),(int)(green/samples),(int)(blue/samples));
            var bounds=Rectangle.FromLTRB(minX,minY,maxX+1,maxY+1);
            if(bounds.Height<4 || bounds.Width<3) continue;
            // The detector includes padding. Use both the ink height and the detector scale
            // to avoid a jump in font size when a line has accents or no descenders.
            int actualH=bounds.Height;
            float est=Math.Clamp(actualH*1.25f,row.Height*.68f,row.Height*.96f);
            if(reading.RowText!=null && reading.RowText[line].Length>=4)
            {
                // The width of the recognized line is a second size estimate, independent
                // of whether this particular line includes accents or descenders.
                using var font=new Font("Arial",80,FontStyle.Regular,GraphicsUnit.Pixel);
                int measured=System.Windows.Forms.TextRenderer.MeasureText(reading.RowText[line],font,new Size(100000,240),
                    System.Windows.Forms.TextFormatFlags.NoPadding | System.Windows.Forms.TextFormatFlags.SingleLine |
                    System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
                float fit=bounds.Width*80f/Math.Max(1,measured);
                if(fit>est*.72f && fit<est*1.28f)est=.82f*fit+.18f*est;
            }
            est=Math.Min(est,Math.Min(150,Math.Max(12,h*.87f)));
            sizes.Add(est);
            inkCount+=rowSeeds.Count;inkArea+=bounds.Width*bounds.Height;
            lines.Add(bounds);inks.Add(fill);
            int grow=Math.Clamp((int)Math.Ceiling(est*.109),3,13);
            foreach(int i in rowSeeds)
            {
                if(Pixels.Delta(rgb[i],fill.ToArgb())<29)seeds.Add(i);
                int x=i%w, y=i/w;
                for(int dy=-grow;dy<=grow;dy++)
                {
                    if(y+dy<0 || y+dy>=h)continue;
                    int dx=(int)Math.Round(Math.Sqrt(grow*grow-dy*dy));
                    int start=Math.Max(0,x-dx),end=Math.Min(w-1,x+dx);
                    mask.AsSpan((y+dy)*w+start,end-start+1).Fill(1);
                }
            }
        }
        if(lines.Count==0 || seeds.Count==0)return null;
        return new Repair(image.Size,lines.ToArray(),inks.ToArray(),sizes.Average(),inkCount>inkArea*.286,mask,seeds,rgb,clear);
    }

    public bool StillPresent(int[] rgb,Span<int> colors)
    {
        // Follow changes in subtitle color while checking that edges are still in the same places.
        Span<int> accum=stackalloc int[Lines.Length*5];
        accum.Clear();
        int n=0,m=0;
        for(int j=0;j<probes.Length;j++)
        {
            int p=rgb[probes[j]];
            int k=lineFor[j]*5;
            accum[k+4]++;
            bool edge=Pixels.Delta(p,rgb[border[j]])>=55;
            if(Pixels.Delta(p,expected[j])<53 && edge)n++;
            if(!edge)continue;
            accum[k]+=(p>>16)&255;accum[k+1]+=(p>>8)&255;accum[k+2]+=p&255;accum[k+3]++;m++;
        }
        if(n<probes.Length*.42 && m<probes.Length*.74)return false;
        for(int j=0;j<Lines.Length;j++)
        {
            int k=j*5,count=accum[k+3];
            if(count<accum[k+4]*.34)return false;
            int original=Inks[j].ToArgb()&0xffffff;
            int tint=count==0 ? original : (accum[k]/count)<<16 | (accum[k+1]/count)<<8 | accum[k+2]/count;
            colors[j]=Pixels.Delta(tint,original)<9?original:tint;
        }
        return true;
    }
    public void Rebuild(int[] rgb,int[] result,int[] scratch)
    {
        int w=Frame.Width;
        for(int k=0;k<indices.Length;k++)
        {
            int packed=weights[k],a=packed&255,b=(packed>>8)&255,c=packed>>16,d=255-a-b-c;
            int r=rgb[left[k]],s=rgb[right[k]],t=rgb[up[k]],u=rgb[down[k]];
            int Channel(int shift) => (a*((r>>shift)&255)+b*((s>>shift)&255)+c*((t>>shift)&255)+d*((u>>shift)&255)+127)/255;
            result[indices[k]]=Channel(16)<<16 | Channel(8)<<8 | Channel(0);
        }
        // Diffuse the reconstructed pixels, with untouched movie pixels as fixed boundaries.
        int[] src=result,dst=scratch;
        for(int pass=0;pass<4;pass++)
        {
            foreach(int i in indices)
            {
                if(i<w || i>=src.Length-w || i%w==0 || i%w==w-1) {dst[i]=src[i];continue;}
                int a=src[i-w],b=src[i-1],c=src[i+1],d=src[i+w],e=src[i];
                int val=((((a&0xff00ff)+(b&0xff00ff)+(c&0xff00ff)+(d&0xff00ff)+(e&0xff00ff)*4)>>3)&0xff00ff)
                       |((((a&0xff00)+(b&0xff00)+(c&0xff00)+(d&0xff00)+(e&0xff00)*4)>>3)&0xff00);
                dst[i]=val;
            }
            (src,dst)=(dst,src);
        }
        reference?.Restore(rgb,result);
    }
    public void CopyReplacement(int[] pixels,int[] destination)
    {
        foreach(int p in indices)destination[p]=pixels[p]&0xffffff;
    }
}
