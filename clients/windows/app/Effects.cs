using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Wavernix {
    internal sealed class Effects : IDisposable {
        readonly Window window;
        readonly Grid snow;
        readonly Border links;
        readonly Image world;
        readonly StackPanel caption;
        Skin skin;
        internal ClockGroup Fall { get; private set; }
        internal bool Paused { get; private set; }
        static readonly Brush[,] tiles=new Brush[2,3];
        const int Tile=352;

        internal Effects(Window window,Grid snow,Border links,Image world,StackPanel caption) {
            this.window=window; this.snow=snow; this.links=links; this.world=world; this.caption=caption;
            window.StateChanged+=Activity;
            window.IsVisibleChanged+=VisibilityChanged;
        }
        void VisibilityChanged(object sender,DependencyPropertyChangedEventArgs e) { Activity(null,null); }
        void Activity(object sender,EventArgs e) {
            SetActive(window.IsVisible && window.WindowState!=WindowState.Minimized);
        }
        internal void SetActive(bool active) {
            if(Fall==null || active!=Paused) return;
            if(active) Fall.Controller.Resume(); else Fall.Controller.Pause();
            Paused=!active;
        }

        // Three small, cached textures. Only the translations change during animation.
        static Brush Flakes(bool night,int layer) {
            int row=night?0:1;
            if(tiles[row,layer]!=null) return tiles[row,layer];
            var random=new Random(731+layer);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()) {
                for(int i=0;i<32-10*layer;i++) {
                    var p=new Point(6+random.Next(Tile-12),6+random.Next(Tile-12));
                    var radius=.65+.4*layer+random.NextDouble()*.65;
                    var color=night?Color.FromRgb(218,245,255):Color.FromRgb(66,125,155);
                    color.A=(byte)((night?1:.7)*(32+layer*16+random.Next(52)));
                    var b=new SolidColorBrush(color);
                    if(layer==2 && i%4==0) {
                        var pen=new Pen(b,1.1);
                        for(int j=0;j<3;j++) {
                            double angle=j*Math.PI/3+i;
                            Vector v=new Vector(Math.Cos(angle),Math.Sin(angle))*radius*2.35;
                            dc.DrawLine(pen,p-v,p+v);
                        }
                    } else dc.DrawEllipse(b,null,p,radius,radius);
                }
            }
            var bitmap=new RenderTargetBitmap(Tile,Tile,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual); bitmap.Freeze();
            var brush=new ImageBrush(bitmap) { TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                Viewport=new Rect(0,0,Tile,Tile) };
            brush.Freeze();
            return tiles[row,layer]=brush;
        }
        void Start() {
            var animation=new ParallelTimeline {Duration=Duration.Forever};
            Timeline.SetDesiredFrameRate(animation,24);
            for(int i=0;i<3;i++) {
                var shift=new TranslateTransform();
                var layer=new Border { Margin=new Thickness(-20,-Tile,-20,0),RenderTransform=shift };
                snow.Children.Add(layer);
                var down=new DoubleAnimation(0,Tile,TimeSpan.FromSeconds(29-7*i)) {RepeatBehavior=RepeatBehavior.Forever};
                var side=new DoubleAnimation(0,(i==1?-1:1)*(9+i*4),TimeSpan.FromSeconds(7+i)) {
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut } };
                animation.Children.Add(down);
                animation.Children.Add(side);
            }
            snow.Visibility=Visibility.Visible;
            Fall=animation.CreateClock();
            for(int i=0;i<3;i++) {
                var shift=(TranslateTransform)snow.Children[i].RenderTransform;
                shift.ApplyAnimationClock(TranslateTransform.YProperty,(AnimationClock)Fall.Children[i*2]);
                shift.ApplyAnimationClock(TranslateTransform.XProperty,(AnimationClock)Fall.Children[i*2+1]);
            }
            Fall.Controller.Begin();
            Paused=false;
            Activity(null,null);
        }
        void Stop() {
            if(Fall==null) return;
            Fall.Controller.Remove();
            Fall=null;
            Paused=false;
            snow.Children.Clear();
            snow.Visibility=Visibility.Collapsed;
        }
        internal void Apply(Skin palette,bool winter,bool profile) {
            if(!winter) Stop();
            else {
                if(Fall==null) Start();
                for(int i=0;i<3;i++) ((Border)snow.Children[i]).Background=Flakes(palette.Night,i);
            }
            if(skin!=palette) links.Background=null;
            skin=palette;
            links.LayoutUpdated-=Layout;
            links.Visibility=profile ? Visibility.Visible : Visibility.Collapsed;
            if(profile) links.LayoutUpdated+=Layout;
            else links.Background=null;
        }
        Rect previousWorld,previousCaption;
        Size previousSize;
        void Layout(object sender,EventArgs e) {
            if(!world.IsArrangeValid || !links.IsArrangeValid || links.ActualWidth<1 || world.ActualHeight<1) return;
            var box=new Rect(world.TranslatePoint(new Point(),links),world.RenderSize);
            var label=new Rect(caption.TranslatePoint(new Point(),links),caption.RenderSize);
            var size=links.RenderSize;
            if(links.Background!=null && box==previousWorld && size==previousSize && label==previousCaption) return;
            previousSize=size; previousWorld=box; previousCaption=label;
            double w=size.Width,h=size.Height;
            var center=new Point(box.X+box.Width*.5,box.Y+box.Height*.446);
            double r=Math.Min(box.Width,box.Height)*.38;
            var drawing=new DrawingGroup();
            using(var d=drawing.Open()) {
                var bounds=new Rect(size);
                d.DrawRectangle(Brushes.Transparent,null,bounds);
                d.PushClip(new RectangleGeometry(bounds));
                var top=new LinearGradientBrush { MappingMode=BrushMappingMode.Absolute,
                    StartPoint=new Point(0,0),EndPoint=new Point(0,68) };
                top.GradientStops.Add(new GradientStop(Colors.Transparent,.53));
                top.GradientStops.Add(new GradientStop(Colors.Black,1));
                d.PushOpacityMask(top);
                // Leave the left-hand profile text on a quiet background.
                var fade=new RadialGradientBrush { MappingMode=BrushMappingMode.Absolute,
                    Center=new Point(label.X,label.Y+label.Height*.5), RadiusX=label.Width+42,RadiusY=label.Height*.64+25 };
                fade.GradientOrigin=fade.Center;
                fade.GradientStops.Add(new GradientStop(Colors.Transparent,.84));
                fade.GradientStops.Add(new GradientStop(Colors.Black,1));
                d.PushOpacityMask(fade);
                double[] targets={-.29,-.09,.08,.23,.55,.72,1.1,1.26,.67,.24,-.2};
                for(int i=0;i<targets.Length;i++) {
                    bool right=i>=8;
                    double angle=right ? Math.PI+(i-9)*.74 : (i-4)*.35;
                    var start=center+new Vector(-Math.Cos(angle),Math.Sin(angle))*r*.93;
                    var end=new Point(right?w*1.08:i==7?w*.83:-w*.07,h*targets[i]);
                    var a=start+new Vector((end.X-start.X)*.4,Math.Sin(angle)*h*.24);
                    var b=new Point(end.X+(start.X-end.X)*.24,end.Y+(i%2==0?1:-1)*h*.19);
                    var geometry=new PathGeometry(new[]{new PathFigure(start,new PathSegment[]{new BezierSegment(a,b,end,true)},false)});
                    var c=i%3==0 ? skin.Light : skin.Halo;
                    var wash=new LinearGradientBrush(Color.FromArgb(120,c.R,c.G,c.B),Color.FromArgb(18,c.R,c.G,c.B),start,end) {
                        MappingMode=BrushMappingMode.Absolute };
                    d.DrawGeometry(null,new Pen(wash,i%3==0?1.35:1),geometry);
                    for(int n=0;n<2;n++) {
                        Point p,t;
                        geometry.GetPointAtFractionLength(.16+.32*n+.035*((i*7)%6),out p,out t);
                        d.DrawEllipse(new RadialGradientBrush(Color.FromArgb(88,c.R,c.G,c.B),Color.FromArgb(0,c.R,c.G,c.B)),null,p,10,10);
                        d.DrawEllipse(skin.Accent,null,p,n==0?2.1:1.55,n==0?2.1:1.55);
                    }
                }
                d.Pop(); d.Pop(); d.Pop();
            }
            var brush=new DrawingBrush(drawing) {ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(size)};
            brush.Freeze();
            links.Background=brush;
        }
        public void Dispose() {
            Stop();
            links.LayoutUpdated-=Layout;
            window.StateChanged-=Activity;
            window.IsVisibleChanged-=VisibilityChanged;
        }
    }
}
