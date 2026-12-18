using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;

namespace SubLens;

// Retain one recent caption-free band, only in RAM. Validate its surroundings
// independently for each small patch. A cut or mismatching motion falls back to
// the spatial rebuild from the current frame, never to an unverified old picture.
internal sealed class ClearFrame
{
    readonly int[] reference;
    readonly long time;
    readonly List<Tile> tiles=[];
    public readonly Size Size;
    const int Side=36;
    sealed record Tile(int[] Replace,int[] Probes,int Left,int Top,int Right,int Bottom)
    {
        public int Dx,Dy;
    }
    public ClearFrame(Bitmap source)
    {
        Size=source.Size;
        reference=new int[Size.Width*Size.Height];
        Pixels.Read(source,reference);
        time=Environment.TickCount64;
    }
    ClearFrame(ClearFrame basis)
    {
        Size=basis.Size;
        reference=basis.reference;
        time=basis.time;
    }
    public ClearFrame WithMask(byte[] mask,int[] affected)
    {
        var m=new ClearFrame(this);
        int w=Size.Width,h=Size.Height;
        foreach(var block in affected.GroupBy(i=>(X:(i%w)/Side,Y:(i/w)/Side)))
        {
            int x0=Math.Max(0,block.Key.X*Side-9),y0=Math.Max(0,block.Key.Y*Side-9);
            int x1=Math.Min(w,(block.Key.X+1)*Side+9),y1=Math.Min(h,(block.Key.Y+1)*Side+9);
            List<int> checks=[];
            for(int y=y0+1;y<y1;y+=5)
            for(int x=x0+((y/5)%2)*2;x<x1;x+=5)
            {
                int index=y*w+x;
                if(mask[index]==0)checks.Add(index);
            }
            if(checks.Count>=18)
                m.tiles.Add(new Tile(block.ToArray(),checks.ToArray(),-x0,-y0,w-x1,h-y1));
        }
        return m;
    }
    public void Restore(int[] current,int[] layer)
    {
        if(Environment.TickCount64-time>6000)return;
        int w=Size.Width;
        foreach(var tile in tiles)
        {
            var pts=tile.Probes;
            int tolerance=pts.Length*9;
            int min=tolerance,bx=0,by=0;
            void Try(int dx,int dy)
            {
                if(dx<tile.Left||dx>tile.Right||dy<tile.Top||dy>tile.Bottom)return;
                int offset=dy*w+dx,score=0;
                foreach(int p in pts)
                {
                    score+=Math.Min(60,Pixels.Delta(current[p],reference[p+offset]));
                    if(score>=min)return;
                }
                min=score;bx=dx;by=dy;
            }
            Try(0,0);
            if(min>pts.Length)
            {
                Try(tile.Dx,tile.Dy);
                for(int sy=-2;sy<=2;sy+=2)
                    for(int sx=-2;sx<=2;sx+=2)
                        Try(tile.Dx+sx,tile.Dy+sy);
                if(min>pts.Length*3)
                {
                    for(int sy=-10;sy<=10;sy+=5)
                    for(int sx=-25;sx<=25;sx+=5)
                        Try(sx,sy);
                }
                if(min<tolerance && min>0)
                {
                    int x=bx,y=by;
                    for(int sy=-2;sy<=2;sy++) for(int sx=-2;sx<=2;sx++)Try(x+sx,y+sy);
                }
            }
            if(min>=tolerance) continue;
            tile.Dx=bx;tile.Dy=by;
            int delta=by*w+bx;
            int amount=Math.Clamp((tolerance-min)*256/(pts.Length*6),0,256);
            foreach(int i in tile.Replace)
            {
                int a=reference[i+delta],b=layer[i];
                // Never transfer old caption ink from a false empty detection.
                if(Pixels.Delta(a,b)>132 && min>pts.Length*2)continue;
                layer[i]=amount==256?a:
                    (((((a&0xff00ff)*amount)+((b&0xff00ff)*(256-amount)))>>8)&0xff00ff)
                     | (((((a&0xff00)*amount)+((b&0xff00)*(256-amount)))>>8)&0xff00);
            }
        }
    }
}
