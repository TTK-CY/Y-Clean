using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class MakeIcon {
    [STAThread] static void Main(string[] args) {
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        byte[][] png=new byte[sizes.Length][];
        for(int i=0;i<sizes.Length;i++){
            FrameworkElement art;
            using(var stream=File.OpenRead(args[0]))art=(FrameworkElement)XamlReader.Load(stream);
            int size=sizes[i];art.Measure(new Size(size,size));art.Arrange(new Rect(0,0,size,size));art.UpdateLayout();
            var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bitmap.Render(art);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var ms=new MemoryStream()){encoder.Save(ms);png[i]=ms.ToArray();}
        }
        using(var output=new BinaryWriter(File.Create(args[1]))) {
            output.Write((short)0);output.Write((short)1);output.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                output.Write((byte)sizes[i]);output.Write((byte)sizes[i]);output.Write((short)0);
                output.Write((short)1);output.Write((short)32);
                output.Write(png[i].Length);output.Write(offset);offset+=png[i].Length;
            }
            foreach(byte[] data in png)output.Write(data);
        }
    }
}

