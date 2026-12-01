using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace InterviewCorgi
{
    public sealed class VisionProbe
    {
        public readonly byte[] Image;
        internal readonly int Expected;
        public VisionProbe()
        {
            var random=new Random(Guid.NewGuid().GetHashCode());
            int a=random.Next(11,90),b=random.Next(11,90);Expected=a+b;
            using(var bitmap=new Bitmap(420,140))
            using(var graphics=Graphics.FromImage(bitmap))
            using(var font=new Font("Arial",36))
            using(var stream=new MemoryStream())
            {
                graphics.Clear(Color.White);
                graphics.DrawString(a+" + "+b+" = ?",font,Brushes.Black,22,35);
                bitmap.Save(stream,ImageFormat.Png);Image=stream.ToArray();
            }
        }
        public bool Accepts(string answer)
        {
            int result;
            return int.TryParse((answer??"").Trim(),out result)&&result==Expected;
        }
    }
}
