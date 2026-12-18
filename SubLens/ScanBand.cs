using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SubLens;

internal readonly record struct ScanBand(Rectangle Area, Rectangle Anchor)
{
    // One extra row of search space on both sides. Never cross a monitor edge.
    public static ScanBand Around(Rectangle selected, Rectangle monitor)
    {
        int margin=Math.Clamp((int)Math.Round(selected.Height*1.35),42,Math.Max(42,monitor.Height/11));
        // Taper the margin when the user has already selected a tall band.
        margin=Math.Min(margin,Math.Max(0,(monitor.Height/3-selected.Height)/2));
        var area=Rectangle.Intersect(monitor,Rectangle.Inflate(selected,0,margin));
        return new(area,new Rectangle(selected.Left-area.Left,selected.Top-area.Top,selected.Width,selected.Height));
    }
    public static List<Rectangle> Connected(List<Rectangle> rows,Rectangle focus)
    {
        int mid=focus.Left+focus.Width/2;
        var main=rows.Where(b=>Rectangle.Intersect(focus,b).Height>=Math.Min(b.Height,focus.Height)*.22)
            .OrderByDescending(b=>Math.Min(b.Width,focus.Width*.45) - Math.Abs(b.Left+b.Width/2-mid)*.7
                - Math.Abs(b.Top+b.Height/2-focus.Top-focus.Height/2)*.65).FirstOrDefault();
        if(main.IsEmpty) return [];
        List<Rectangle> group=[main];
        foreach(int direction in new[]{-1,1})
        {
            var neighbor=rows.Where(b=>{
                double h=Math.Max(main.Height,b.Height);
                double step=(b.Y+b.Height*.5-main.Y-main.Height*.5)*direction;
                return step>=.55*h && step<=1.85*h && Math.Min(main.Height,b.Height)>=h*.51
                    && (Math.Abs(b.Left+b.Width/2-main.Left-main.Width/2)<Math.Max(h*1.9,focus.Width*.15)
                        || Math.Abs(b.Left-main.Left)<h*.7 || Math.Abs(b.Right-main.Right)<h*.7);
            }).OrderBy(b=>Math.Abs(b.Y-main.Y)).FirstOrDefault();
            if(!neighbor.IsEmpty) group.Add(neighbor);
        }
        return group.OrderBy(r=>r.Top).ToList();
    }
    public static bool Moved(Rectangle[]? a,Rectangle[]? b)
    {
        if(a==null || b==null) return a!=b;
        if(a.Length!=b.Length) return true;
        for(int i=0;i<a.Length;i++)
        {
            int d=Math.Max(4,a[i].Height/7);
            if(Math.Abs(a[i].Left-b[i].Left)>d || Math.Abs(a[i].Right-b[i].Right)>d ||
                Math.Abs(a[i].Top+a[i].Bottom-b[i].Top-b[i].Bottom)>2*d) return true;
        }
        return false;
    }
}
