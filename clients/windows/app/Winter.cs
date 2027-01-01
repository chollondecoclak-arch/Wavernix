using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wavernix {
    // All coordinates are local to the embedded illustration. No timers, downloads or input.
    static partial class Artwork {
        static void Snowflake(DrawingContext d,double x,double y,double size,double tilt,Color tint) {
            var pen=Line(tint,1.35);
            d.PushTransform(new TranslateTransform(x,y));
            d.PushTransform(new ScaleTransform(size/13,size/13));
            d.PushTransform(new RotateTransform(tilt));
            for(int i=0;i<6;i++) {
                d.PushTransform(new RotateTransform(i*60));
                Stroke(d,pen,"M0 -2V-13 M-3.4 -10L0 -7L3.4 -10 M0 -5L3.5 -2");
                d.Pop();
            }
            d.Pop();d.Pop();d.Pop();
        }
        static void Star(DrawingContext d,Point center,double r) {
            Glow(d,center,r*2.2,r*2.2,"#76FFC86A");
            d.PushTransform(new TranslateTransform(center.X,center.Y));
            d.PushTransform(new ScaleTransform(r/10,r/10));
            Shape(d,Gradient("#FFEDB6","#EA984F",69),"M0 -11L3 -3 10 -3 5 2 6 9 0 6 -6 9 -5 2 -10 -3 -3 -3Z");
            d.Pop(); d.Pop();
        }
        static void Pine(DrawingContext d,double x,double y,double h,bool bright,bool night) {
            d.PushTransform(new TranslateTransform(x,y));
            d.PushTransform(new ScaleTransform(h/152,h/152));
            var wood=Gradient("#735141","#422F2F",5);
            d.DrawRoundedRectangle(wood,null,new Rect(-6,-32,12,32),2,2);
            var foliage=Gradient(night?"#2A7C78":"#448B84",night?"#0F363F":"#265560",45);
            var ice=Gradient(night?"#DCEBF2":"#FCFCFD",night?"#658FA8":"#97BDC5",79);
            var shadow=Gradient("#46304B60","#A00B2A31",76);
            for (int n=0;n<4;n++) {
                double k=1-n*.165;
                d.PushTransform(new TranslateTransform(0,-16-n*27));
                d.PushTransform(new ScaleTransform(k,.9-.07*n));
                Shape(d,foliage,"M0 -75Q-11 -37 -48 -5Q-39 -2 -32 -3L-38 2Q-22 4 -14 0Q-5 7 11 4Q15 1 17 2Q27 8 45 2L38 -4L49 -3Q11 -40 0 -75Z");
                Shape(d,shadow,"M-36 -16Q-8 -10 28 -21L13 -42L-17 -44Z");
                Shape(d,ice,"M0 -75Q-8 -46 -43 -11Q-29 -6 -20 -15Q-22 -8 -9 -12Q-2 -3 8 -11Q26 -7 25 -15Q32 -8 42 -11Q12 -38 0 -75Z");
                if(bright) {
                    var cord=Line(C("#9E8550"),.8);
                    Stroke(d,cord,"M-30 -25Q-4 -9 30 -28");
                    for(int i=0;i<5;i++) {
                        double u=i/4.0;
                        var p=new Point(60*u-30,-25+32*u-35*u*u);
                        var bulb=(i+n)%3==0 ? C("#FD826C"):C("#FFD681");
                        Glow(d,p,8,8,Alpha(bulb,130));
                        d.DrawEllipse(new SolidColorBrush(bulb),null,p,2.1,2.3);
                    }
                }
                d.Pop();d.Pop();
            }
            if(bright) Star(d,new Point(0,-148),10);
            d.Pop();d.Pop();
        }
        static void Gift(DrawingContext d,double x,double y,double size,bool red) {
            d.PushTransform(new TranslateTransform(x,y));
            d.PushTransform(new ScaleTransform(size/30,size/30));
            var paper=red?Gradient("#DB665C","#AE3F43",46):Gradient("#46A4A0","#216566",64);
            var gold=Gradient("#FFE6A5","#E0A254",17);
            d.DrawRoundedRectangle(paper,null,new Rect(-14,-24,28,24),2,2);
            d.DrawRectangle(Solid("#3A342233"),null,new Rect(-14,-19,28,3));
            d.DrawRoundedRectangle(paper,null,new Rect(-16,-25,32,7),2,2);
            d.DrawRectangle(gold,null,new Rect(-3,-25,6,25));
            Stroke(d,Line(C("#FFD68B"),2.6),"M0 -25C-19 -30 -5 -40 0 -25C6 -40 19 -29 0 -25");
            d.Pop();d.Pop();
        }
        static void Snowman(DrawingContext d,double x,double y,double zoom,bool red,bool night) {
            d.PushTransform(new TranslateTransform(x,y));
            d.PushTransform(new ScaleTransform(red?zoom:-zoom,zoom));
            var snow=new RadialGradientBrush(C(night?"#ECF4F7":"#FEFFFF"),C(night?"#81A9C3":"#A3C7DA")){
                GradientOrigin=new Point(.34,.19),Center=new Point(.43,.39),RadiusX=.65,RadiusY=.68};
            snow.GradientStops.Insert(1,new GradientStop(C(night?"#CDDFEB":"#E1F1F7"),.64));
            var branch=Line(C(night?"#AB7663":"#885347"),3.1);
            Stroke(d,branch,"M-26 -34L-47 -50L-49 -62 M-47 -50L-56 -54 M-47 -50L-43 -59 M26 -37L47 -56L54 -64 M47 -56L46 -70 M47 -56L58 -57");
            var shade=red?"#903142":"#195463";
            var wool=Gradient(red?"#F48A70":"#71CFBB",red?"#AC3449":"#166B70",48);
            var cream=Gradient("#FEF5E4","#C4DAE4",75);
            var stripe=Line(C("#B1FFF0D0"),2.8);
            var eye=Solid("#20344A");
            d.DrawEllipse(snow,null,new Point(0,-31),35,33);
            foreach(double v in new[]{-34,-21}) d.DrawEllipse(eye,null,new Point(4,v),2.6,2.6);
            Shape(d,Solid("#41546C91"),"M-25 -56Q1 -42 25 -54Q15 -37 -25 -47Z");
            Shape(d,wool,"M-20 -56Q-13 -50 -25 -21L-9 -17Q1 -32 -5 -56Z");
            Stroke(d,stripe,"M-22 -27L-8 -24 M-20 -33L-6 -30");
            for(int k=0;k<5;k++) d.DrawLine(Line(C(shade),2),new Point(-24+3*k,-21+k),new Point(-25+3*k,-16+k));
            Shape(d,wool,"M-25 -64Q-35 -56 -26 -51Q-6 -43 21 -49Q32 -52 25 -64Z");
            d.DrawEllipse(snow,null,new Point(0,-76),27,25);
            d.DrawEllipse(eye,null,new Point(-5,-77),2.3,2.95);
            d.DrawEllipse(eye,null,new Point(14,-78),2.25,2.8);
            d.DrawEllipse(Solid("#94F49089"),null,new Point(-12,-70),5.4,2.9);
            d.DrawEllipse(Solid("#94F49089"),null,new Point(20,-71),4.3,2.8);
            Shape(d,Gradient("#FFB553","#E56B31",85),"M4 -75Q1 -73 5 -68Q12 -68 21 -75Z");
            Stroke(d,Line(C("#43566A"),1.65),"M0 -65Q6 -60 12 -66");
            d.PushTransform(new RotateTransform(-9,0,-94));
            Shape(d,wool,"M-27 -89Q-28 -111 -15 -117Q-2 -124 13 -114Q24 -107 26 -90Z");
            Stroke(d,stripe,"M-24 -104Q2 -110 21 -102");
            Stroke(d,Line(C("#80FFF1E2"),1.3),"M-25 -99Q1 -104 24 -97");
            d.DrawEllipse(cream,null,new Point(-12,-122),9,9);
            d.DrawRoundedRectangle(cream,null,new Rect(-30,-97,60,12),6,6);
            for (int i=-25;i<=26;i+=4) d.DrawLine(Line(C("#48859AA5"),1),new Point(i,-94),new Point(i,-86));
            d.Pop();
            d.Pop(); d.Pop();
        }
        static void Village(DrawingContext d,bool left,bool night) {
            var rng=new Random(left?311:67);
            var ice=night?"#ABC2D6":"#EEF7FF";
            var shade=night?"#27435B":"#B1CEDF";
            if(!left) d.PushTransform(new MatrixTransform(-1,0,0,1,218,0));
            for(int k=0;k<6;k++) {
                d.PushOpacity(.23+k*.05);
                Pine(d,9+k*33,169+rng.Next(18),rng.Next(40,109),false,night);
                d.Pop();
            }
            Shape(d,Gradient(ice,shade,86),"M0 137Q69 164 139 159Q180 153 218 184V196H0Z");
            if(!left) d.Pop();
            if(left) {
                Pine(d,32,165,137,false,night);
                Pine(d,157,170,66,false,night);
                Snowman(d,94,180,.99,true,night);
                Gift(d,50,181,26,false);
            } else {
                Pine(d,157,170,149,true,night);
                Pine(d,34,174,52,false,night);
                Snowman(d,88,183,.78,false,night);
                Gift(d,140,181,31,true);
                Gift(d,168,186,20,false);
            }
            Shape(d,Gradient(ice,shade,80),"M0 168Q89 185 135 179Q167 175 218 188V207H0Z");
            Shape(d,Gradient(ice,shade,84),"M0 190Q59 179 103 192Q170 202 218 191V223H0Z");
            for(int k=0;k<49;k++) {
                double r=.3+rng.NextDouble()*1.7;
                d.DrawEllipse(Solid("#A9E9F9FF"),null,new Point(rng.Next(218),rng.Next(184)),r,r);
            }
        }
        internal static BitmapSource Winter(bool night,int part) {
            var visual=new DrawingVisual();
            using(var d=visual.RenderOpen()) {
                if(part==0) {
                    d.PushTransform(new ScaleTransform(1.5,1.5));
                    var rng=new Random(328);
                    Color ice=C(night?"#D5F3FF":"#4073A2");
                    for(int i=0;i<136;i++) {
                        double x=rng.Next(790)+5,y=rng.Next(336)+12,r=.4+rng.NextDouble()*1.45;
                        if(Math.Abs(x-400)<116 || (x>647 && y<51)) continue;
                        d.DrawEllipse(new SolidColorBrush(Alpha(ice,rng.Next(56,168))),null,new Point(x,y),r,r);
                    }
                    int[,] flakes={{54,92,12},{188,124,8},{293,55,6},{119,213,10},{221,253,7},{590,94,8},
                                  {705,97,13},{633,196,7},{756,243,9},{580,294,6},{48,245,6},{523,34,6}};
                    for(int i=0;i<flakes.GetLength(0);i++)
                        Snowflake(d,flakes[i,0],flakes[i,1],flakes[i,2],rng.Next(60),Alpha(ice,night?169:119));
                    d.Pop();
                } else {
                    d.PushTransform(new ScaleTransform(2,2));
                    // Taper the snow into the page, leaving the central text area clear.
                    var vertical=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
                    vertical.GradientStops.Add(new GradientStop(Colors.White,0));
                    vertical.GradientStops.Add(new GradientStop(Colors.White,.77));
                    vertical.GradientStops.Add(new GradientStop(Colors.Transparent,.96));
                    var edge=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
                    edge.GradientStops.Add(new GradientStop(Colors.Transparent,0));
                    edge.GradientStops.Add(new GradientStop(Colors.White,part==1?.11:.3));
                    edge.GradientStops.Add(new GradientStop(Colors.White,part==1?.7:.89));
                    edge.GradientStops.Add(new GradientStop(Colors.Transparent,1));
                    d.PushOpacityMask(vertical);
                    d.PushOpacityMask(edge);
                    Village(d,part==1,night);
                    d.Pop();d.Pop();d.Pop();
                }
            }
            return part==0 ? Bitmap(visual,1200,540) : Bitmap(visual,436,448);
        }
    }
}
