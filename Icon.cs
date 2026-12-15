using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static class IconBuilder
{
    [STAThread] public static void Main()
    {
        var app=new Application();
        ResourceDictionary theme;
        using (var s=File.OpenRead("Theme.xaml")) theme=(ResourceDictionary)XamlReader.Load(s);
        var mark=(DrawingImage)theme["Mark"];
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        List<byte[]> images=new List<byte[]>();
        foreach(int n in sizes)
        {
            var v=new DrawingVisual();
            using (var c=v.RenderOpen()) c.DrawImage(mark,new Rect(0,0,n,n));
            var bmp=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
            bmp.Render(v);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=new MemoryStream()){png.Save(stream);images.Add(stream.ToArray());}
        }
        using(var w=new BinaryWriter(File.Create("QingRun.ico")))
        {
            w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)sizes.Length);
            int start=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++)
            {
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((ushort)0);
                w.Write((ushort)1);w.Write((ushort)32);
                w.Write(images[i].Length);w.Write(start);
                start+=images[i].Length;
            }
            foreach(var image in images)w.Write(image);
        }
        app.Shutdown();
    }
}
