using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
internal static class Mark {
 static void Main(){
  var sizes=new[]{16,24,32,48,64,128,256};
  var samples=new List<byte[]>();
  foreach(int size in sizes){
   using(var image=new Bitmap(size,size,PixelFormat.Format32bppArgb))
   using(var g=Graphics.FromImage(image))
   using(var path=new GraphicsPath())
   using(var brush=new SolidBrush(Color.FromArgb(232,49,70)))
   using(var bytes=new MemoryStream()){
    g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(size/64f,size/64f);
    path.AddArc(2,2,30,30,180,90);path.AddArc(32,2,30,30,270,90);path.AddArc(32,32,30,30,0,90);path.AddArc(2,32,30,30,90,90);path.CloseFigure();
    g.FillPath(brush,path);g.FillPolygon(Brushes.White,new PointF[]{new PointF(23,17),new PointF(48,32),new PointF(23,47)});
    image.Save(bytes,ImageFormat.Png);samples.Add(bytes.ToArray());
   }
  }
  using(var w=new BinaryWriter(File.Create("Kadr.ico"))){
   w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
   int pos=6+sizes.Length*16;
   for(int i=0;i<sizes.Length;i++){var n=(byte)(sizes[i]%256);w.Write(n);w.Write(n);w.Write((short)0);w.Write((short)1);w.Write((short)32);w.Write(samples[i].Length);w.Write(pos);pos+=samples[i].Length;}
   foreach(var b in samples)w.Write(b);
  }
 }
}

