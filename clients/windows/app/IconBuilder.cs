using System;
using System.IO;
using System.Windows.Media.Imaging;
using System.Collections.Generic;

namespace Wavernix {
    internal class IconBuilder {
        static void WritePng(string directory,string name,BitmapSource image) {
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(Path.Combine(directory,name+".png"))) png.Save(file);
        }
        [STAThread] public static void Main(string[] args) {
            foreach(var skin in Skin.All) {
                WritePng(args[1],skin.Control+".world",Artwork.Globe(skin));
                WritePng(args[1],skin.Control+".mark",Artwork.Mark(96,skin));
                WritePng(args[1],skin.Control+".festive",Artwork.Mark(96,skin,true));
            }
            for(int row=0;row<2;row++) for(int part=0;part<3;part++)
                WritePng(args[1],"Winter"+row+"."+part,Artwork.Winter(row==0,part));
            WritePng(args[1],"Wavernix",Artwork.Mark(256,Skin.All[1]));
            WritePng(args[1],"Wavernix-winter",Artwork.Mark(256,Skin.All[1],true));
            int[] sizes={16,24,32,48,64,128,256};
            var images=new List<byte[]>();
            using(var output=new BinaryWriter(File.Create(args[0]))) {
                output.Write((ushort)0);
                output.Write((ushort)1);
                output.Write((ushort)sizes.Length);
                int offset=6+sizes.Length*16;
                foreach(int size in sizes) {
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(Artwork.Mark(size,Skin.All[1])));
                    using (var memory=new MemoryStream()) {
                        png.Save(memory);
                        byte[] bytes=memory.ToArray();
                        images.Add(bytes);
                        output.Write((byte)(size%256)); output.Write((byte)(size%256));
                        output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)32);
                        output.Write(bytes.Length); output.Write(offset);
                        offset+=bytes.Length;
                    }
                }
                foreach(var image in images) output.Write(image);
            }
        }
    }
}
