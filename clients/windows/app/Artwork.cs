using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wavernix {
    // All art is local. The decorative globe contains no server or location data.
    static partial class Artwork {
        static Color C(string value) { return (Color)ColorConverter.ConvertFromString(value); }
        static Brush Solid(string value) { return new SolidColorBrush(C(value)); }
        static Color Alpha(Color color,int alpha) { color.A=(byte)alpha; return color; }
        static Color Mix(Color left,Color right,double ratio) {
            return Color.FromRgb((byte)(left.R*(1-ratio)+right.R*ratio),
                (byte)(left.G*(1-ratio)+right.G*ratio),(byte)(left.B*(1-ratio)+right.B*ratio));
        }
        static Brush Gradient(Color a,Color b,double angle) { return new LinearGradientBrush(a,b,angle); }
        static Brush Gradient(string a,string b,double angle) { return Gradient(C(a),C(b),angle); }
        static Pen Line(Color color,double weight) {
            return new Pen(new SolidColorBrush(color),weight) {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        }
        static void Stroke(DrawingContext dc,Pen pen,string path) { dc.DrawGeometry(null,pen,Geometry.Parse(path)); }
        static void Glow(DrawingContext d,Point at,double rx,double ry,Color c) {
            d.DrawEllipse(new RadialGradientBrush(c,Alpha(c,0)),null,at,rx,ry);
        }
        static void Shape(DrawingContext dc,Brush fill,string path) {
            dc.DrawGeometry(fill,null,Geometry.Parse(path));
        }
        static void Glow(DrawingContext dc,Point center,double rx,double ry,string color) {
            Color c=C(color);
            dc.DrawEllipse(new RadialGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B)),null,center,rx,ry);
        }
        // The wave has the same silhouette at every size and in every palette.
        internal static BitmapSource Mark(int pixels,Skin skin,bool winter=false) {
            var sea=skin.Sky;
            var foam=Mix(sea,Colors.White,.64);
            var depth=Mix(sea,C("#072040"),.34);
            var dusk=Mix(skin.Light,C("#08152E"),.25);
            var visual=new DrawingVisual();
            using (var d=visual.RenderOpen()) {
                d.PushTransform(new ScaleTransform(pixels/100.0,pixels/100.0));
                var tile=new RectangleGeometry(new Rect(0,0,100,100),26,26);
                d.PushClip(tile);
                d.DrawGeometry(Gradient(Mix(sea,C("#091C30"),.74),C("#070F22"),68),null,tile);
                Glow(d,new Point(80,60),60,65,Alpha(skin.Light,61));
                Glow(d,new Point(14,22),58,52,Alpha(sea,68));
                // Interlocking crests, with a swept tip cut from the leading edge.
                Shape(d,Gradient(foam,sea,77),
                    "M5 31C15 26 24 30 28 42L34 58L43 76C35 85 25 81 21 70L12 42Q9 34 5 31Z");
                Shape(d,Gradient(depth,sea,-75),
                    "M24 76Q30 79 35 64L43 40C46 30 55 29 60 39L64 50L55 45L46 71Q39 90 24 76Z");
                Shape(d,Gradient(foam,sea,64),
                    "M41 46C46 34 53 64 58 74Q64 85 75 78L79 69L69 58L60 37C56 27 45 29 42 42Z");
                Shape(d,Gradient(dusk,sea,-80),
                    "M57 71Q64 82 69 60L75 37Q78 23 95 20C90 26 89 34 87 44L81 65C77 83 63 88 57 71Z");
                Shape(d,Gradient(Colors.White,sea,104),
                    "M64 75C76 67 66 25 95 20C85 25 84 35 81 47C78 60 74 75 64 75Z");
                if(pixels>=24) {
                    d.DrawRoundedRectangle(null,Line(Alpha(foam,70),1.25),new Rect(.8,.8,98.4,98.4),25.5,25.5);
                    Shape(d,Solid("#DFFBFF"),"M36 12Q37 20 44 21Q37 22 36 30Q35 22 28 21Q35 20 36 12Z");
                }
                if(winter) WinterMark(d);
                d.Pop();
                d.Pop();
            }
            return Bitmap(visual,pixels,pixels);
        }
        static void WinterMark(DrawingContext d) {
            var snow=Gradient("#FFFFFF","#B8E3FF",85);
            // Curved stocking cap on the right-hand crest, leaving the central W open.
            Shape(d,Gradient("#FF6358","#B01644",75),
                "M91 22Q85 -5 68 5Q59 10 54 18L63 16Q70 15 71 30Z");
            Shape(d,Solid("#9C1D3E"),"M62 15Q69 11 76 9Q71 14 77 25L71 28Q70 15 62 15Z");
            Shape(d,Solid("#FF8970"),"M67 7Q79 0 85 15Q77 6 67 7Z");
            Shape(d,snow,"M68 26Q77 16 91 15C97 15 98 24 92 25Q82 26 73 34C68 37 63 30 68 26Z");
            d.DrawEllipse(snow,null,new Point(55,18),6.8,6.8);
            d.DrawEllipse(Brushes.White,null,new Point(54,16),4,3);
            Shape(d,snow,"M6 31Q6 26 13 26Q18 22 23 28Q29 28 29 37Q26 40 23 35Q21 39 19 34L14 32Q8 35 6 31Z");
            Shape(d,snow,"M43 40Q44 29 50 30Q57 26 61 39L56 37Q54 44 51 37Q46 35 43 40Z");
            var crystal=Line(C("#DDF7FF"),1.8);
            Stroke(d,crystal,"M12 61V75M6 64L18 72M6 72L18 64 M90 54V64M86 56L94 62M86 62L94 56");
            d.DrawEllipse(Brushes.White,null,new Point(49,83),2.3,2.3);
            d.DrawEllipse(Brushes.White,null,new Point(84,79),1.8,1.8);
        }
        static BitmapSource Bitmap(DrawingVisual visual,int w,int h) {
            var img=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            img.Render(visual); img.Freeze(); return img;
        }

        // Simplified silhouettes in degrees. Projected onto the sphere as a dot grid.
        const string Land =
            "M-17 35 L-6 36 4 37 10 36 12 32 19 31 25 32 31 31 34 27 36 21 43 12 51 12 49 6 43 -2 41 -10 39 -16 35 -20 34 -25 28 -33 19 -35 15 -29 12 -18 13 -12 8 -4 9 4 3 6 -4 5 -11 7 -17 14 -16 21 -10 27 Z "+
            "M-9 36L-9 43 -2 44 -5 48 -1 49 3 51 8 54 8 57 13 55 18 55 23 54 27 59 22 60 17 56 13 56 10 59 5 59 6 63 13 68 24 71 33 70 41 66 40 64 34 65 42 68 46 67 52 69 60 68 68 72 75 68 80 74 94 76 108 77 113 73 123 73 131 71 138 72 144 71 156 72 163 69 174 70 178 65 170 63 160 60 156 52 150 56 143 59 135 54 140 48 132 42 126 36 122 39 120 31 118 25 108 21 109 15 105 10 101 14 103 3 98 7 97 17 91 22 88 20 82 16 77 7 73 13 70 21 66 24 57 26 51 30 49 26 56 23 58 19 52 16 45 13 42 17 38 24 35 31 31 36 23 36 26 41 32 42 32 46 27 45 23 41 22 36 18 40 14 45 12 44 17 40 15 38 9 44 3 43 -1 40 -6 36 Z "+
            "M-8 50L-4 53 -6 57 -4 59 0 56 2 52 -1 50 Z M-11 51L-10 55 -7 55 -7 52 Z M-25 64L-18 66 -13 65 -15 63 -21 63Z "+
            "M-75 79L-57 83 -30 83 -15 80 -19 74 -24 69 -32 66 -44 59 -49 64 -53 69 -62 74Z "+
            "M-166 69L-139 70 -127 71 -117 68 -109 69 -99 72 -89 69 -83 63 -93 58 -83 54 -78 62 -69 58 -62 52 -55 51 -54 47 -65 44 -72 40 -78 34 -80 27 -82 25 -87 30 -96 28 -98 20 -90 19 -86 21 -83 12 -78 9 -78 6 -90 12 -98 17 -109 21 -117 33 -124 42 -123 49 -132 55 -144 60 -158 60Z "+
            "M-80 8L-73 12 -63 10 -54 5 -48 1 -37 -5 -36 -10 -40 -18 -47 -25 -51 -30 -59 -38 -65 -50 -69 -55 -75 -51 -72 -39 -70 -23 -81 -5Z "+
            "M45 -24L44 -18 50 -12 49 -20 47 -25 Z M-83 70L-80 74 -69 72 -64 66 -65 62 -72 65Z "+
            "M37 46L37 43 41 42 44 44 40 46 Z M48 47L51 48 53 44 51 37 48 40 Z M13 78L23 80 28 78 18 76Z "+
            "M131 33L139 39 141 44 144 44 142 37 137 34Z M97 4L105 -4 115 -7 116 0 109 6 106 2Z";

        // This generator is linked only to IconBuilder. Project the land once per build.
        static readonly Point Center=new Point(400,357);
        const double Radius=306;
        static readonly List<Point>[] dots=Project();
        static List<Point>[] Project() {
            var land=Geometry.Parse("F0 "+Land);
            var groups=new List<Point>[16];
            for(int n=0;n<groups.Length;n++) groups[n]=new List<Point>();
            var rng=new Random(19);
            double st=Math.Sin(.43),ct=Math.Cos(.43);
            for(double y=-89;y<90;y+=.85) {
                double lat=y*Math.PI/180, cos=Math.Cos(lat),sin=Math.Sin(lat);
                int count=(int)(425*cos)+1;
                for(int col=0;col<count;col++) {
                    double x=360.0*col/count-180;
                    double lon=(x-16)*Math.PI/180,forward=cos*Math.Cos(lon);
                    double depth=forward*ct+sin*st;
                    if(depth<=.04 || !land.FillContains(new Point(x,y))) continue;
                    var p=new Point(Center.X+Radius*cos*Math.Sin(lon),Center.Y-Radius*(sin*ct-forward*st));
                    groups[(int)(15*(.16+.84*depth)*(.55+.45*rng.NextDouble()))].Add(p);
                }
            }
            return groups;
        }
        static void Glint(DrawingContext d,Point p,double r,Color color) {
            d.PushTransform(new TranslateTransform(p.X,p.Y));
            d.PushTransform(new ScaleTransform(r/10,r/10));
            Shape(d,new SolidColorBrush(color),"M0 -10Q0 0 7 0Q0 0 0 10Q0 0 -7 0Q0 0 0 -10Z");
            d.Pop(); d.Pop();
        }
        static void Aurora(DrawingContext d,Skin skin) {
            var bg=skin.Ground;
            var a=skin.Sky;
            var b=skin.Light;
            var rng=new Random(23);
            d.DrawRectangle(new SolidColorBrush(bg),null,new Rect(0,0,800,800));
            Glow(d,new Point(265,120),355,252,Alpha(b,skin.Night?79:53));
            Glow(d,new Point(540,127),323,210,Alpha(a,skin.Night?67:44));
            // Fine translucent curtains, interrupted by a second, cooler band of light.
            for(int i=0;i<800;i++) {
                double wave=Math.Sin(i*.021+1)*5+Math.Sin(i*.037)*3;
                double y=112+49*Math.Cos(i*.009-.35)+21*Math.Sin(i*.016)+wave;
                double h=135+40*Math.Sin(i*.033)+rng.NextDouble()*19;
                var c=Mix(b,a,.52+.48*Math.Sin(i*.014));
                var g=new LinearGradientBrush {StartPoint=new Point(0,0), EndPoint=new Point(0,1)};
                int opacity=(int)((skin.Night?76:49)*(.67+.33*Math.Cos(i*.015))*(.8+rng.NextDouble()*.2));
                g.GradientStops.Add(new GradientStop(Alpha(c,0),0));
                g.GradientStops.Add(new GradientStop(Alpha(c,opacity/2),.74));
                g.GradientStops.Add(new GradientStop(Alpha(c,opacity),.947));
                g.GradientStops.Add(new GradientStop(Alpha(c,0),1));
                d.DrawRectangle(g,null,new Rect(i,y-h,1.08,h));
            }
            var starlight=skin.Night ? Mix(a,Colors.White,.77) : Mix(b,bg,.16);
            for(int n=0;n<265;n++) {
                var p=new Point(rng.Next(800),rng.Next(450));
                double r=.28+rng.NextDouble()*.9;
                d.DrawEllipse(new SolidColorBrush(Alpha(starlight,rng.Next(50,179))),null,p,r,r);
                if(n%31==1) Glint(d,p,r*5,Alpha(starlight,171));
            }
            foreach(var p in new[]{new Point(122,73),new Point(610,58),new Point(695,170),new Point(186,187)}) {
                Glow(d,p,15,15,Alpha(a,114)); Glint(d,p,7,starlight);
            }
            Stroke(d,new Pen(Gradient(Alpha(starlight,0),Alpha(starlight,178),161),1.25),"M212 6L103 62");
            Stroke(d,new Pen(Gradient(Alpha(starlight,0),Alpha(starlight,135),161),.85),"M255 19L188 53");
        }
        static void Earth(DrawingContext d,Skin skin) {
            Color a=skin.Sky,b=skin.Light,baseColor=skin.Ground;
            Color rim=skin.Night?Mix(a,Colors.White,.28):a;
            var atmosphere=new RadialGradientBrush();
            atmosphere.GradientStops.Add(new GradientStop(Alpha(a,0),.78));
            atmosphere.GradientStops.Add(new GradientStop(Alpha(a,94),.88));
            atmosphere.GradientStops.Add(new GradientStop(Alpha(a,0),1));
            d.DrawEllipse(atmosphere,null,Center,Radius*1.14,Radius*1.14);
            var ocean=new RadialGradientBrush(Mix(baseColor,b,.27),Mix(baseColor,a,.08)) {
                GradientOrigin=new Point(.24,.09),Center=new Point(.32,.33),RadiusX=.76,RadiusY=.75};
            d.DrawEllipse(ocean,null,Center,Radius,Radius);
            d.PushClip(new EllipseGeometry(Center,Radius,Radius));
            Glow(d,new Point(595,109),275,198,Alpha(a,60));
            Glow(d,new Point(212,224),230,263,Alpha(b,49));
            var gridPen=Line(Alpha(rim,47),.8);
            for(int i=-5;i<=5;i++) {
                double ratio=i/6.0;
                var meridian=new StreamGeometry();
                using(var path=meridian.Open()) {
                    for(int t=0;t<=100;t++) {
                        double arc=Math.PI*t/100;
                        var p=new Point(Center.X+Radius*Math.Sin(ratio*Math.PI/2)*Math.Sin(arc),
                            Center.Y-Radius*Math.Cos(arc));
                        if(t==0) path.BeginFigure(p,false,false); else path.LineTo(p,true,false);
                    }
                }
                d.DrawGeometry(null,gridPen,meridian);
            }
            for(int n=1;n<12;n++) {
                double phi=n*Math.PI/12;
                d.DrawEllipse(null,Line(Alpha(rim,30),.8),new Point(400,357-Radius*Math.Cos(phi)*.96),
                    Radius*Math.Sin(phi),Radius*.087);
            }
            for(int k=0;k<dots.Length;k++) {
                double blend=k/15.0;
                var paint=new SolidColorBrush(Alpha(rim,(int)(51+blend*133)));
                double r=.60+.86*blend;
                foreach(var p in dots[k]) d.DrawEllipse(paint,null,p,r,r);
            }
            var edge=new RadialGradientBrush();
            edge.GradientStops.Add(new GradientStop(Alpha(a,0),.84));
            edge.GradientStops.Add(new GradientStop(Alpha(a,50),.978));
            edge.GradientStops.Add(new GradientStop(Alpha(rim,151),1));
            d.DrawEllipse(edge,null,Center,Radius,Radius);
            d.Pop();
            d.DrawEllipse(null,new Pen(Gradient(Alpha(rim,193),Alpha(b,28),81),1.3),Center,Radius,Radius);
            foreach(var p in new[]{new Point(212,117),new Point(548,89)}) {
                Glow(d,p,38,38,Alpha(rim,110)); Glow(d,p,15,15,Alpha(rim,107));
            }
            var arcPen=new Pen(Gradient(Alpha(rim,32),Alpha(rim,170),19),1.24);
            Stroke(d,arcPen,"M41 307Q138 23 486 143Q607 186 726 302 M39 169Q154 279 483 134Q655 63 754 122");
            Stroke(d,new Pen(Gradient(Alpha(b,40),Alpha(rim,149),117),1.15),
                "M56 263C262 50 577 362 766 212 M136 360Q262 161 650 248");
            foreach(var p in new[]{new Point(146,164),new Point(249,202),new Point(485,143),new Point(567,242),
                new Point(650,98),new Point(668,242),new Point(293,239),new Point(203,291)}) {
                Glow(d,p,19,19,Alpha(rim,135));
                d.DrawEllipse(null,Line(Alpha(rim,117),1),p,6,6);
                d.DrawEllipse(new SolidColorBrush(skin.Night?Mix(rim,Colors.White,.7):a),null,p,2.7,2.7);
            }
        }
        internal static BitmapSource Globe(Skin skin) {
            var visual=new DrawingVisual();
            using(var d=visual.RenderOpen()) {
                d.PushTransform(new ScaleTransform(1.4,1.4));
                Aurora(d,skin);
                Earth(d,skin);
                var falloff=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
                falloff.GradientStops.Add(new GradientStop(Alpha(skin.Ground,0),.31));
                falloff.GradientStops.Add(new GradientStop(Alpha(skin.Ground,55),.62));
                falloff.GradientStops.Add(new GradientStop(skin.Ground,.94));
                d.DrawRectangle(falloff,null,new Rect(0,0,800,800));
                d.Pop();
            }
            return Bitmap(visual,1120,1120);
        }
    }
}
