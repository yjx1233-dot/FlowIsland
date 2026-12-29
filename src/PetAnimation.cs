using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island
{
    internal static class PetCatalog
    {
        internal const string DefaultId = "spider-duo";
        internal static readonly Dictionary<string,string> Names = new Dictionary<string,string>
        {
            { DefaultId, "双人蜘蛛侠" }
        };

        internal static string Resolve(string id)
        {
            return id != null && Names.ContainsKey(id) ? id : DefaultId;
        }
    }

    // Same compact frame table as the Qt renderer. Bitmap data is loaded only
    // when enabled. Crop atlas regions lazily and reuse them between rounds.
    internal sealed class PetAtlas
    {
        internal const double Density = 1.5;
        internal sealed class Frame
        {
            internal Int32Rect Crop;
            internal double X, Y, Progress, Ax, Ay, Pin, Strength;
            internal BitmapSource Image;
        }

        internal sealed class Clip
        {
            internal string Name;
            internal double Duration;
            internal Frame[] Frames;
            internal Frame At(double p, out double progress)
            {
                double sample = Math.Max(0, Math.Min(1,p)) * (Frames.Length-1);
                int index = (int)sample;
                double a = Frames[index].Progress, b = Frames[Math.Min(index+1, Frames.Length-1)].Progress;
                progress = a + (b-a)*(sample-index);
                return Frames[(int)(sample+.5)];
            }
        }

        readonly BitmapSource sheet;
        internal readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>();

        static Stream Open(string name)
        {
            var stream = Program.Resource("pets." + name);
            if (stream == null) throw new InvalidDataException("Missing pet resource: " + name);
            return stream;
        }

        internal PetAtlas(string id)
        {
            // Resolve only known built-in IDs. New skins can reuse this motion vocabulary.
            string name = PetCatalog.Resolve(id);
            using (var png = Open(name + ".png"))
            {
                sheet = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                sheet.Freeze();
            }
            using (var reader = new StreamReader(Open(name + ".txt")))
            {
                string header;
                while ((header = reader.ReadLine()) != null)
                {
                    var parts = header.Split(' ');
                    var clip = new Clip { Name = parts[0], Duration = int.Parse(parts[1], CultureInfo.InvariantCulture)/1000.0,
                        Frames = new Frame[int.Parse(parts[2], CultureInfo.InvariantCulture)] };
                    for (int j=0; j<clip.Frames.Length; ++j)
                    {
                        var line = reader.ReadLine();
                        if (line == null) throw new InvalidDataException("Incomplete pet clip");
                        var v = Array.ConvertAll(line.Split(' '), n => int.Parse(n, CultureInfo.InvariantCulture));
                        if (v.Length != 11 || v[0]<0 || v[1]<0 || v[2]<1 || v[3]<1 ||
                            v[0]+v[2]>sheet.PixelWidth || v[1]+v[3]>sheet.PixelHeight)
                            throw new InvalidDataException("Invalid pet frame");
                        clip.Frames[j] = new Frame {
                            Crop = new Int32Rect(v[0],v[1],v[2],v[3]),
                            X = v[4]/Density, Y = v[5]/Density, Progress = v[6]/10000.0,
                            Ax = v[7]/Density, Ay = v[8]/Density, Pin = v[9]/10000.0, Strength = v[10]/1000.0
                        };
                    }
                    Clips.Add(clip.Name, clip);
                }
            }
        }

        internal void Draw(DrawingContext dc, Frame frame)
        {
            if (frame.Image == null)
            {
                frame.Image = new CroppedBitmap(sheet, frame.Crop);
                frame.Image.Freeze();
            }
            dc.DrawImage(frame.Image, new Rect(frame.X,frame.Y,frame.Crop.Width/Density,frame.Crop.Height/Density));
        }
    }

    internal sealed class PetAnimation
    {
        static readonly string[] Upper = "run roll reel creep spring skid tumble kick hops dash leap feint".Split();
        static readonly string[] Lower = "swing zip glide hangwalk run creep skate reel dart feint".Split();
        static readonly string[] TopPause = "camera freeze juggle salute duck orbit windmill look".Split();
        static readonly string[] BottomPause = "nap bungee pendulum camera duck salute orbit".Split();
        static readonly string[] Hits = "jab fight-kick web sweep evade riposte".Split();
        static readonly string[] Meetings = "vault pass selfie pull".Split();
        static readonly Pen Outline = Silk(Color.FromRgb(49,72,99), 1.9);
        static readonly Pen Thread = Silk(Color.FromRgb(239,250,255), .94);
        static Pen Silk(Color color,double width)
        {
            var pen = new Pen(new SolidColorBrush(color),width);
            pen.Freeze();
            return pen;
        }

        // U is a fraction of the *current* straight edge. A quota page change
        // or an elastic resize never invalidates the endpoints of a move.
        sealed class Walker
        {
            internal int Face, Direction, Edge;
            internal double U, Start, End, Since, Duration, Angle;
            internal bool Return, Paused;
            internal PetAtlas.Clip Clip;
            internal readonly Queue<string> Recent = new Queue<string>();
        }

        readonly PetAtlas atlas;
        readonly Random random = new Random();
        readonly Walker a = new Walker(), b = new Walker();
        readonly Queue<string> rounds = new Queue<string>();
        readonly Queue<string> history = new Queue<string>();
        PetAtlas.Clip pair;
        bool mirror, started, requested, joining, fight, converging;
        bool solo;
        double sizeFactor=1, speedFactor=1, actionRate=1, previousSeconds;
        double now, began, nextMeet, nextFight, radius, length, scale, origin, middle;
        int lane, pairFace;
        bool canLeft, canRight;

        internal PetAnimation(string id) { atlas = new PetAtlas(id); }
        internal void Duel()
        {
            if (solo) return;
            requested = true;
            FinishGesture(a);
            FinishGesture(b);
        }

        void FinishGesture(Walker w)
        {
            double remaining=w.Since+w.Duration-now;
            if (w.Clip == null || remaining<=.36) return;
            // Keep the current pose, but wind down promptly on a menu request.
            w.Duration*=.36/remaining;
            w.Since=now+.36-w.Duration;
        }

        internal void Configure(bool single, int size, int speed, int frequency, bool eco)
        {
            if (solo!=single)
            {
                solo=single;
                started=joining=requested=converging=false;
                pair=null;
                a.Clip=b.Clip=null;
                a.Angle=b.Angle=a.Edge=b.Edge=0;
                rounds.Clear();
            }
            sizeFactor=Clamp(size,60,140)/100;
            speedFactor=Clamp(speed,60,140)/100;
            double rate=Clamp(frequency,60,140)/100*(eco ? .5 : 1);
            if (actionRate!=rate)
            {
                nextMeet=now+Math.Max(0,nextMeet-now)*actionRate/rate;
                nextFight=now+Math.Max(0,nextFight-now)*actionRate/rate;
                actionRate=rate;
            }
        }

        double RandomBetween(double low,double high) { return low+(high-low)*random.NextDouble(); }
        static double Clamp(double x,double low,double high) { return Math.Min(high,Math.Max(low,x)); }
        static double Ease(double u) { return u*u*(3-2*u); }

        string Choose(string[] list,Queue<string> recent)
        {
            int start = random.Next(list.Length);
            string pick = list[start];
            for (int i=0; i<list.Length; i++)
            {
                pick = list[(start+i)%list.Length];
                if (!recent.Contains(pick)) break;
            }
            recent.Enqueue(pick);
            while (recent.Count > 4) recent.Dequeue();
            return pick;
        }

        void StartPair(bool combat)
        {
            rounds.Clear();
            if (combat)
            {
                rounds.Enqueue("guard");
                int count = random.Next(3,5);
                for (int i=0; i<count; ++i) rounds.Enqueue(Choose(Hits,history));
                rounds.Enqueue("exit");
                nextFight = now + RandomBetween(17,25)/actionRate;
            }
            else rounds.Enqueue(Choose(Meetings,history));
            joining = converging = false;
            pair = null;
            NextRound();
        }

        void NextRound()
        {
            began = now;
            mirror = random.Next(2)==1;
            pair = atlas.Clips[rounds.Dequeue()];
        }

        void Separate()
        {
            pair = null;
            nextMeet = now + RandomBetween(6,11)/actionRate;
            a.Face = b.Face = pairFace;
            a.U = middle - 27*scale/length;
            b.U = middle + 27*scale/length;
            a.Direction = -1; b.Direction = 1;
            a.Clip = b.Clip = null;
            a.Edge = b.Edge = 0;
            a.Paused = b.Paused = true;
        }

        void Travel(Walker w,string name,double end,double duration)
        {
            w.Start=w.U; w.End=end;
            if (w.Start!=end) w.Direction=end>w.Start?1:-1;
            w.Edge=0; w.Angle=0; w.Since=now;
            w.Clip=atlas.Clips[name];
            w.Duration=duration>0 ? duration : w.Clip.Duration*RandomBetween(.89,1.13);
            w.Paused=w.Start==end;
        }

        void Turn(Walker w,int edge)
        {
            Travel(w,random.Next(2)==0?"creep":"run",w.U,RandomBetween(.85,1.46));
            w.Edge=edge; w.Direction=edge;
            w.Return=lane!=0;
        }

        void Advance(Walker w)
        {
            if (w.Clip==null) return;
            double p=Clamp((now-w.Since)/w.Duration,0,1), progress;
            w.Clip.At(p,out progress);
            w.U=w.Start+(w.End-w.Start)*Clamp(progress,0,1);
            if (w.Edge!=0)
            {
                w.Angle=w.Return ? 90*Ease(1-Math.Abs(2*p-1)) : 180*Ease(p);
                if ((w.Edge<0&&!canLeft) || (w.Edge>0&&!canRight)) p=1;
            }
            if (p>=1)
            {
                if (w.Edge!=0)
                {
                    if (!w.Return) w.Face*=-1;
                    w.Direction=-w.Edge;
                }
                w.U=w.End; w.Clip=null; w.Angle=0; w.Edge=0;
            }
        }

        void Wander(Walker w, Walker other)
        {
            if (w.Clip!=null) return;
            bool left=w.U<=0 && w.Direction<0;
            bool right=w.U>=1 && w.Direction>0;
            double low=0,high=1,gap=52*scale/length;
            double to=other.Clip==null?other.U:other.End;
            if ((left&&canLeft && (solo || Math.Min(other.U,to)>=gap)) ||
                (right&&canRight && (solo || Math.Max(other.U,to)<=1-gap)))
            {
                Turn(w,left?-1:1);
                return;
            }
            if (!solo && (w.Face==other.Face || other.Edge!=0))
            {
                if (w.U<other.U) high=Math.Min(other.U,to)-gap;
                else low=Math.Max(other.U,to)+gap;
            }
            // Frequency controls time between tricks independently of stride speed.
            if (!w.Paused && random.NextDouble() < 1-actionRate)
            {
                Travel(w,"wait",w.U,RandomBetween(.65,1.22)/actionRate);
                return;
            }
            if (!w.Paused && random.NextDouble()<.25*actionRate)
            {
                Travel(w,Choose(w.Face>0?TopPause:BottomPause,w.Recent),w.U,0);
                return;
            }
            if (random.Next(5)==0 && !w.Paused) w.Direction*=-1;
            if ((w.Direction>0?high-w.U:w.U-low)*length<18*scale) w.Direction*=-1;
            double space=(w.Direction>0?high-w.U:w.U-low)*length;
            if (space<3*scale)
            {
                Travel(w,"look",w.U,.63);
                return;
            }
            double distance=Math.Min(space,RandomBetween(54,171)*scale);
            if (space-distance<32*scale) distance=space;
            double end=Clamp(w.U+w.Direction*distance/length,0,1);
            if (end<.0001 || end>.9999) end=Math.Round(end);
            string name=Choose(w.Face>0?Upper:Lower,w.Recent);
            if (random.NextDouble()>actionRate) name=random.Next(2)==0?"run":"creep";
            Travel(w,name,end,atlas.Clips[name].Duration*RandomBetween(.87,1.12)*Clamp(distance/(100*scale),.78,1.36));
        }

        // A meeting waits for movement to finish. When the actors face opposite
        // edges, one first travels around a free end of the capsule.
        void Join()
        {
            if (a.Clip!=null || b.Clip!=null) return;
            if (a.Face!=b.Face)
            {
                int edge=canLeft && (!canRight || a.U+b.U>1) ? -1:1;
                if (!canLeft && !canRight) a.Face=b.Face;
                else
                {
                    Walker w=(edge<0?a.U<b.U:a.U>b.U)?a:b;
                    Walker other=w==a?b:a;
                    double end=edge<0?0:1;
                    if (Math.Abs(other.U-end)<.38)
                        Travel(other,"run",.5,.6);
                    if (w.U!=end) Travel(w,"dash",end,.47+Math.Abs(w.U-end)*length/240);
                    else Turn(w,edge);
                    return;
                }
            }
            pairFace=a.Face;
            double half=27*scale/length;
            double limit=Math.Max(.25,half);
            middle=Clamp((a.U+b.U)/2,limit,1-limit);
            Walker first=a.U<b.U?a:b, second=first==a?b:a;
            double dist=Math.Max(Math.Abs(first.U-middle+half),Math.Abs(second.U-middle-half))*length;
            if (converging || dist<=1) { StartPair(fight); return; }
            converging=true;
            double duration=.32+dist/215;
            Travel(first,"run",middle-half,duration);
            Travel(second,"run",middle+half,duration);
        }

        void Adapt(double width,double height,double above,double below,double left,double right)
        {
            radius=height*.5;
            scale=Math.Min(sizeFactor,Math.Min((width-height)/(solo?55:110),Math.Max(above,below)/84));
            canLeft=left>=42*scale;canRight=right>=42*scale;
            // Leave space for swinging and props at a screen edge or satellite.
            double margin=Math.Min(38*scale,(width-(solo?12:54)*scale)*.5);
            origin=Math.Max(radius,margin-left);
            length=width-origin-Math.Max(radius,margin-right);
            if (pair!=null)
            {
                double half=27*scale/length;
                middle=Clamp(middle,half,1-half);
            }
            int allowed=above+.000001<84*scale ? -1:below+.000001<84*scale ? 1:0;
            if (allowed==0 && lane!=0 && Math.Min(above,below)<88*scale) allowed=lane;
            if (allowed!=lane && allowed!=0)
            {
                pairFace=allowed;
                if (pair==null)
                {
                    a.Face=b.Face=allowed;
                    a.Edge=b.Edge=0;
                    a.Angle=b.Angle=0;
                    a.Clip=b.Clip=null;
                    a.Direction=a.U<b.U?-1:1;
                    b.Direction=-a.Direction;
                }
            }
            lane=allowed;
        }

        void PaintOne(DrawingContext dc, Walker w,double u)
        {
            var clip=w.Clip??atlas.Clips["wait"];
            double p=w.Clip==null ? now%clip.Duration/clip.Duration : (now-w.Since)/w.Duration;
            double progress;
            var frame=clip.At(p,out progress);
            double angle=w.Edge*w.Face*w.Angle;
            double x=origin+length*u+radius*w.Edge*Math.Sin(w.Angle*Math.PI/180);
            double y=radius*(1-w.Face*Math.Cos(w.Angle*Math.PI/180));
            var matrix=Matrix.Identity;
            matrix.Scale(scale*w.Direction*(w.Edge!=0 && w.Return && p>.5 ? -1:1),scale*w.Face);
            matrix.Rotate(angle);
            matrix.Translate(x,y);
            dc.PushTransform(new MatrixTransform(matrix));
            if (frame.Pin>=0 && frame.Strength>0)
            {
                var from=new Point(frame.Ax,frame.Ay);
                double pin=(w.Start+(w.End-w.Start)*frame.Pin-u)*length*w.Direction/scale;
                var to=from+(new Point(pin,0)-from)*frame.Strength;
                dc.DrawLine(Outline,from,to);
                dc.DrawLine(Thread,from,to);
            }
            atlas.Draw(dc,frame);
            dc.Pop();
        }

        internal void Draw(DrawingContext dc,double seconds,double width,double height,
            double above,double below,double left,double right)
        {
            if (width<=height || height<=0 || Math.Max(above,below)<1) return;
            if (started) now+=Math.Max(0,seconds-previousSeconds)*.67*speedFactor;
            previousSeconds=seconds;
            Adapt(width,height,above,below,left,right);
            if (!started)
            {
                started=true;pairFace=lane==0?1:lane;middle=.5;
                if (solo)
                {
                    a.U=.5; a.Face=pairFace; a.Direction=random.Next(2)==0?1:-1; a.Paused=true;
                }
                else StartPair(true);
            }
            if (requested)
            {
                requested=false;
                if (pair!=null) StartPair(true);
                else { joining=true;fight=true; }
            }
            if (pair!=null && now-began>=pair.Duration)
            {
                if (rounds.Count!=0) NextRound();
                else Separate();
            }
            if (pair==null)
            {
                Advance(a);
                if (!solo) Advance(b);
                if (!solo && !joining && (now>=nextFight || (now>=nextMeet && a.Face==b.Face)))
                {
                    joining=true;
                    fight=now>=nextFight;
                }
                if (joining) Join();
                else { Wander(a,b); if (!solo) Wander(b,a); }
            }

            // Even-odd clipping leaves a two-unit contact strip for feet and webs.
            var mask = new GeometryGroup { FillRule=FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(new Rect(-left,-above,width+left+right,height+above+below)));
            if (height>4) mask.Children.Add(new RectangleGeometry(new Rect(2,2,width-4,height-4),radius-2,radius-2));
            dc.PushClip(mask);
            if (pair!=null)
            {
                double progress;
                var frame=pair.At((now-began)/pair.Duration,out progress);
                var matrix=new Matrix(mirror?-scale:scale,0,0,pairFace*scale,
                    origin+middle*length,pairFace>0?0:height);
                dc.PushTransform(new MatrixTransform(matrix));
                atlas.Draw(dc,frame);
                dc.Pop();
            }
            else if (solo) PaintOne(dc,a,a.U);
            else
            {
                double x=a.U,y=b.U;
                // During shrinking the old reservations may no longer fit.
                double half=Math.Min(.5,24*scale/length);
                if (a.Face==b.Face && Math.Abs(x-y)<2*half)
                {
                    double mid=Clamp((x+y)*.5,half,1-half);
                    x=mid+(a.U<=b.U?-half:half);
                    y=2*mid-x;
                }
                PaintOne(dc,a,x);PaintOne(dc,b,y);
            }
            dc.Pop();
        }
    }
}
