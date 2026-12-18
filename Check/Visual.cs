using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SubLens;
static class Visual
{
    internal static void Render()
    {
        var app=new Application();
        var cover=new Captions(new System.Drawing.Rectangle(45,42,780,88),new Settings());
        cover.Open();
        Console.WriteLine("Shareable overlay initialized, visibility="+cover.Visible);
        cover.Close();
        var studio=new Studio(new Settings());
        var root=(FrameworkElement)studio.Content;
        void RenderRoot(string filename)
        {
            root.Measure(new Size(506,Double.PositiveInfinity));
            root.Arrange(new Rect(0,0,506,root.DesiredSize.Height));
            root.UpdateLayout();
            var bmp=new RenderTargetBitmap(506,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            using var f=File.Create(filename+".png");
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(f);
            Console.WriteLine(filename+" "+root.RenderSize+" "+studio.SourcePick.Text+" to "+studio.TargetPick.Text);
        }
        RenderRoot("main");
        studio.TargetPick.SelectedItem=SubLens.Language.Find("Chinese (Traditional)");
        studio.SourcePick.SelectedItem=SubLens.Language.Find("Korean");
        studio.Large.IsChecked=true;
        studio.Reselect.Visibility=Visibility.Visible;studio.ActionText.Text="Resume translation";
        RenderRoot("resume");
        var graphic=(Canvas)studio.Mark.Child;
        var iconFile=File.Create("SubLens/SubLens.ico");
        using var io=new BinaryWriter(iconFile);
        int[] sizes=[16,24,32,48,64,128,256];
        io.Write((ushort)0);io.Write((ushort)1);io.Write((ushort)sizes.Length);
        int pos=6+16*sizes.Length;
        int index=0;
        foreach(int n in sizes)
        {
            var layer=new DrawingVisual();
            using (var g=layer.RenderOpen()) g.DrawRectangle(new VisualBrush(graphic),null,new Rect(0,0,n,n));
            var bitmap=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
            bitmap.Render(layer);
            using var bytes=new MemoryStream();
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));enc.Save(bytes);
            if(n==128) File.WriteAllBytes("icon.png",bytes.ToArray());
            io.Seek(6+index++*16,SeekOrigin.Begin);
            io.Write((byte)n);io.Write((byte)n);io.Write((ushort)0);io.Write((ushort)1);io.Write((ushort)32);
            io.Write((int)bytes.Length);io.Write(pos);io.Seek(pos,SeekOrigin.Begin);io.Write(bytes.ToArray());
            pos+=(int)bytes.Length;
        }
    }
}

