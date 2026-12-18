using System;
using System.Windows;
using System.Windows.Media;

namespace SubLens;

// Resolution-independent landscape behind the caption sizing example.
public sealed class Vista : FrameworkElement
{
    static Color C(string hex) => (Color)ColorConverter.ConvertFromString("#"+hex);
    static Brush B(string hex) => new SolidColorBrush(C(hex));
    static Brush Fade(string a, string b) => new LinearGradientBrush(C(a),C(b),90);
    protected override void OnRender(DrawingContext g)
    {
        g.PushTransform(new ScaleTransform(ActualWidth/456,ActualHeight/165));
        var clip = new RectangleGeometry(new Rect(0,0,456,165),13,13);
        g.PushClip(clip);
        var sky = new LinearGradientBrush(new GradientStopCollection {
            new(C("514894"),0), new(C("9261AB"),.32),new(C("F49894"),.77),new(C("FFD296"),1)},90);
        g.DrawRectangle(sky,null,new(0,0,456,98));
        var rng=new Random(17);
        for(int i=0;i<45;i++)
        {
            double r=rng.NextDouble()*.8;
            g.DrawEllipse(B("9CFFF5D9"),null,new(rng.Next(455),rng.Next(55)),r,r);
        }
        g.DrawEllipse(new RadialGradientBrush(C("9DFFBB6A"),C("00FFB36B")),null,new(324,57),92,73);
        g.DrawEllipse(Fade("FFF5C8","FFBD7D"),null,new(324,56),23,23);
        void Shape(string color, string geometry) => g.DrawGeometry(B(color),null,Geometry.Parse(geometry));
        Shape("82FFB18F","M 0,50 L 64,45 76,46 129,43 86,49 110,50 17,55 0,53 Z M 342,40 L 385,35 405,36 456,30 456,33 381,41 Z M 233,60 L 302,56 337,56 313,59 310,58 Z");
        Shape("B1FCAE90","M 293,65 L 358,62 371,63 420,56 355,67 Z");
        Shape("A46791","M0,40 L43,53 71,48 93,58 124,49 145,57 160,57 181,71 196,67 207,70 232,57 251,68 266,66 284,80 302,78 314,70 323,76 346,66 355,69 393,48 409,46 432,27 456,36 456,100 0,100 Z");
        Shape("D18491","M 124,49 L 111,57 99,60 96,63 120,57 Z M 232,57 L 207,70 225,65 222,70 Z M 432,27 L 410,47 386,54 410,52 415,44 Z");
        Shape("6B5083","M0,30 L27,45 40,48 52,61 64,62 74,67 106,64 128,70 150,67 169,78 182,77 204,86 233,76 244,77 274,91 294,87 310,90 336,80 349,81 377,64 394,67 420,54 430,56 456,43 456,100 0,100Z");
        Shape("453D70","M0,48 L46,57 71,71 98,77 131,74 164,86 197,91 243,89 263,95 342,90 362,84 375,78 389,77 412,61 426,67 456,43 456,104 0,104Z");
        g.DrawRectangle(Fade("C384A1","362F5E"),null,new(0,96,456,69));
        for(int i=0;i<140;i++)
        {
            int y=rng.Next(97,165);
            double width=rng.Next(3,32);
            double x=rng.Next(456);
            g.DrawRectangle(B(x>283&&x<350 ? "76FFCA95":"33534779"),null,new(x,y,width,0.5+rng.NextDouble()));
        }
        for(int i=0;i<19;i++)
            g.DrawRectangle(B("A7FFD997"),null,new(313+rng.Next(-15,14),96+i*1.95,rng.Next(2,26),1));
        void Fir(double x, double y, double height, string color)
        {
            var bush=B(color);
            g.DrawRectangle(bush,null,new(x-height*.018,y-height*.72,height*.036,height*.72));
            for (int j=0;j<6;j++)
            {
                double w=height*(.043+j*.019), top=y-height+j*height*.111;
                var geo=new StreamGeometry();
                using (var ctx=geo.Open())
                {
                    ctx.BeginFigure(new(x,top),true,true);
                    ctx.LineTo(new(x-w,top+height*.29),true,false);
                    ctx.LineTo(new(x,top+height*.245),true,false);
                    ctx.LineTo(new(x+w,top+height*.295),true,false);
                }
                g.DrawGeometry(bush,null,geo);
            }
        }
        Shape("292855","M0,71 L42,86 82,92 110,90 136,96 199,105 185,108 114,108 51,119 0,118 Z M456,69 L434,75 395,91 345,99 370,103 433,102 456,110 Z");
        for(int i=0;i<46;i++)
        {
            var x=rng.Next(0,148);
            Fir(x,85+x*.118,rng.Next(8,29),"292855");
            x=rng.Next(362,458);
            Fir(x,102-(x-362)*.20,rng.Next(6,22),"292855");
        }
        Shape("171B3E","M0,86 L38,106 85,115 104,124 159,130 199,142 247,148 285,165 0,165 Z M456,84 L430,94 392,114 355,121 375,127 393,127 361,139 298,165 456,165Z");
        for(int i=0;i<30;i++)
        {
            int x=rng.Next(0,123);
            Fir(x,104+.25*x,(1-x/160.0)*rng.Next(33,93),"171B3E");
            x=rng.Next(385,460);
            Fir(x,136-(x-385)*.45,(x-352)/110.0*rng.Next(18,92),"171B3E");
        }
        Shape("10152F","M 0,128 L42,113 92,137 113,137 168,156 240,165 0,165 Z M456,127 L429,132 413,130 366,145 320,155 299,165 456,165Z");
        Fir(46,145,89,"10152F"); Fir(26,162,105,"10152F"); Fir(420,160,86,"10152F"); Fir(398,167,59,"10152F");
        Shape("382A59","M 173,32 Q179,31 182,36 Q185,32 191,33 Q185,34 182,39 Q178,34 173,32 Z M 201,24 Q205,24 207,27 Q209,24 213,25 Q209,26 207,29 Q205,26 201,24 Z M 213,41 Q218,40 220,43 Q222,40 226,40 Q222,42 220,45 Q216,42 213,41 Z");
        g.DrawRectangle(Fade("0012142C","65121126"),null,new(0,94,456,71));
        g.Pop(); g.Pop();
    }
}
