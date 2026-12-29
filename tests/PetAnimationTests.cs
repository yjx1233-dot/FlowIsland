using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island
{
    internal sealed partial class Host
    {
        static void CheckPetAnimation()
        {
            Check(PetCatalog.Resolve("../missing") == PetCatalog.DefaultId, "unknown companion falls back to built-in ID");
            var pets = new PetAnimation(PetCatalog.DefaultId);
            var visual = new DrawingVisual();
            var sheet = new DrawingVisual();
            int[] widths = { 450, 322, 196, 100, 168, 232, 450 };
            using (var scene = sheet.RenderOpen())
            {
                for (int i = 0; i < widths.Length; i++)
                {
                    // Hold the same frame while moving the edges of a live duel.
                    int w = widths[i], h = w == 100 ? 30 : 34;
                    bool above = i % 2 == 1;
                    using (var dc = visual.RenderOpen())
                    {
                        dc.PushTransform(new TranslateTransform(56,85));
                        pets.Draw(dc,0,w,h,above?240:0,above?0:240,0,0);
                        dc.Pop();
                    }
                    var image = new RenderTargetBitmap(w+112,204,96,96,PixelFormats.Pbgra32);
                    image.Render(visual);
                    var pixels = new byte[image.PixelWidth*204*4];
                    image.CopyPixels(pixels,image.PixelWidth*4,0);
                    int l=w, r=0, count=0;
                    for (int j=3; j<pixels.Length; j+=4)
                    {
                        if (pixels[j]<80) continue;
                        int x=j/4%image.PixelWidth-56, y=j/4/image.PixelWidth-85;
                        if (x<0 || x>=w || (above ? y>2 : y<h-3))
                            throw new Exception("Pet crossed an unavailable edge");
                        l=Math.Min(l,x); r=Math.Max(r,x); count++;
                    }
                    Check(count>160 && r-l>=40 && Math.Abs(l+r-w)<6,
                        "paired pose stays centered on " + w + " unit strip");
                    int offset=above?54:9;
                    double left=235-w*.5;
                    scene.DrawRoundedRectangle(Brushes.MidnightBlue,null,new Rect(left,i*95+offset,w,h),h*.5,h*.5);
                    scene.DrawImage(image,new Rect(left-56,i*95+offset-85,image.PixelWidth,204));
                }
            }
            var proof = new RenderTargetBitmap(470,95*widths.Length,96,96,PixelFormats.Pbgra32);
            proof.Render(sheet);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(proof));
            using (var output=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pet-widths.png")))
                png.Save(output);

            // Exercise travel, turns, synchronized moves and changes of available edges.
            for (int i=1; i<=2400; i++)
            {
                if (i%433==0) pets.Duel();
                double above=i<800?6:240, below=i>1600?2:240;
                int width=widths[(i/19)%widths.Length];
                using (var dc=visual.RenderOpen())
                    pets.Draw(dc,i/15.0,width,34,above,below,i%180<40?0:150,150);
                var rect=visual.ContentBounds;
                if (rect.IsEmpty || rect.Left < -57 || rect.Right>width+57 ||
                    rect.Top < -Math.Min(above,85)-1 || rect.Bottom>35+Math.Min(below,85))
                    throw new Exception("Pet escaped overlay bounds: " + rect);
            }
            Check(true,"moving pets and duels respect changing strip and work-area bounds");
            // Changing the clock rate must not seek to an unrelated frame.
            double t=161;
            pets=new PetAnimation(PetCatalog.DefaultId);
            pets.Configure(false,100,100,100,false);
            pets.Duel();
            using (var dc=visual.RenderOpen()) pets.Draw(dc,t,450,34,100,0,100,100);
            var large=visual.ContentBounds;
            pets.Configure(false,100,140,60,true);
            using (var dc=visual.RenderOpen()) pets.Draw(dc,t,450,34,100,0,100,100);
            Check(large==visual.ContentBounds,"changing pet speed preserves the animation playhead");
            pets.Configure(false,60,100,100,false);
            using (var dc=visual.RenderOpen()) pets.Draw(dc,t,450,34,100,0,100,100);
            Check(visual.ContentBounds.Width < large.Width*.7, "smaller companions scale down");
            pets.Configure(true,100,100,100,false);
            pets.Duel();
            using (var dc=visual.RenderOpen()) pets.Draw(dc,t,450,34,100,0,100,100);
            Check(visual.ContentBounds.Width < large.Width*.65, "single-mode ignores a duel command");
            for (int i=1; i<=1200; i++)
            {
                if (i%80==1) pets.Configure(true,140,140,i%160==1?60:140,i%160==1);
                using (var dc=visual.RenderOpen())
                    pets.Draw(dc,t+i/12.0,widths[(i/23)%widths.Length],34,i<600?0:130,130,120,120);
                var rect=visual.ContentBounds;
                if (rect.IsEmpty || rect.Left < -80 || rect.Top < (i<600?0:-120) || rect.Bottom>154)
                    throw new Exception("Single pet escaped bounds: " + rect);
            }
            Check(true,"large single companion respects the available edges in power-saving and normal modes");
        }
    }
}
