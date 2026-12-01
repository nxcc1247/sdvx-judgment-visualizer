using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace VoltexScope {
    internal static class LaneSpeedHud {
        static string ReadText(Bitmap image,OcrEngine engine,Rectangle box,int vertical,int threshold){
            double x=image.Width/1080.0,y=image.Height/1920.0;
            var source=Rectangle.FromLTRB((int)Math.Round(box.Left*x),(int)Math.Round(box.Top*y),
                (int)Math.Round(box.Right*x),(int)Math.Round(box.Bottom*y));
            using(var crop=new Bitmap(box.Width*4+64,box.Height*vertical+36)){
                using(var g=Graphics.FromImage(crop)){
                    g.Clear(Color.Black);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new Rectangle(32,18,box.Width*4,box.Height*vertical),source,GraphicsUnit.Pixel);
                }
                var pixels=new byte[crop.Width*crop.Height*4];
                var bits=crop.LockBits(new Rectangle(0,0,crop.Width,crop.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);}finally{crop.UnlockBits(bits);}
                for(int i=0;i<pixels.Length;i+=4){
                    byte ink=(byte)(Math.Min(pixels[i],Math.Min(pixels[i+1],pixels[i+2]))>threshold?0:255);
                    pixels[i]=pixels[i+1]=pixels[i+2]=ink;pixels[i+3]=255;
                }
                using(var writer=new DataWriter()){
                    writer.WriteBytes(pixels);
                    using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,crop.Width,crop.Height)){
                        var op=engine.RecognizeAsync(bitmap);
                        try{
                            var wait=Stopwatch.StartNew();
                            while(op.Status==AsyncStatus.Started && wait.ElapsedMilliseconds<1800)Thread.Sleep(8);
                            if(op.Status!=AsyncStatus.Completed){op.Cancel();return "";}
                            return op.GetResults().Text;
                        }finally{op.Close();}
                    }
                }
            }
        }
        internal static double? Read(Bitmap image){
            if(image.Width<540 || Math.Abs((double)image.Width/image.Height-9.0/16)>.02)return null;
            var engine=OcrEngine.TryCreateFromLanguage(new Language("en-US"))??OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null)return null;
            string label=Regex.Replace(ReadText(image,engine,new Rectangle(28,487,141,15),6,140).ToUpperInvariant(),"[^A-Z]","");
            // The cabinet's squared D is sometimes recognized as O.
            if(label!="LANESPEED" && label!="LANESPEEO")return null;
            foreach(int threshold in new[]{110,140}){
                string digits=Regex.Replace(ReadText(image,engine,new Rectangle(100,507,76,20),4,threshold),@"\s","").Replace('·','.').Replace('．','.');
                if(Regex.IsMatch(digits,@"^(?:[1-9]\.[0-9]{2}|10\.00)$"))return double.Parse(digits,CultureInfo.InvariantCulture);
            }
            return null;
        }
        internal static double? Sample(Process game){
            var api=new LocalGameApi(game);
            using(var client=api.Open(1600)){
                int id=0;var json=new JavaScriptSerializer{MaxJsonLength=4*1024*1024};
                var data=SpiceReader.Request(client.GetStream(),api.Cipher(),json,ref id,"capture","get_jpg",0,90,1);
                if(data==null || data.Count<4 || !(data[3] is string))return null;
                using(var stream=new MemoryStream(Convert.FromBase64String((string)data[3])))
                using(var picture=new Bitmap(stream))return Read(picture);
            }
        }
    }
}
