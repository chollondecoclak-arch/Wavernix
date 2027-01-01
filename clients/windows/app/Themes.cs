using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wavernix {
    sealed class Skin {
        static readonly string[] Roles={"Page","Panel","Ink","Muted","Tint","Line","Blue","Contrast","Danger"};
        // Keep the persisted IDs. Each palette has its own neutral surfaces and two sky colours.
        // Page, panel, text, secondary text, selection, border, accent, power face, glyph, sky A, sky B.
        internal static readonly Skin[] All = {
            new Skin(0,"Light","Themes0",false,"E5EFED F2F7F5 183B38 425F5B CDE8DE BED6CF 146D5C C2E7DD 125F51 219E85 3D91BA"),
            new Skin(1,"Dark","Themes1",true,"101923 192531 DDE8EF A4B9C9 193C3E 2E404D 6CD6BB 214840 91E4CE 45E3C6 569CF4"),
            new Skin(2,"Ocean","Themes2",true,"10192E 19263F E0EAFB A8BFDB 213C5C 304567 80C3FB 23415F A7D8FF 5BBAFF 6D80FC"),
            new Skin(3,"Iris","Themes3",true,"1D192F 29243E ECE4F8 BFB3D2 403455 423852 C7AAF3 473568 DCC7FF B099FF F084BF"),
            new Skin(5,"Ice","Themes4",false,"E4EDF6 F2F6FB 1C3551 425B75 CEDFF3 BED2E8 245884 C6DFF6 244F79 3879C7 499EAC")
        };
        // Saved IDs are stable even if a palette is retired or the list is reordered.
        internal readonly int Id;
        internal static Skin FromId(int id) {
            foreach(var skin in All) if(skin.Id==id) return skin;
            return All[1];
        }
        internal readonly string Control,titleKey;
        internal string Title { get { return Lang.T(titleKey); } }
        internal readonly bool Night;
        internal readonly Brush Accent,Orb,OrbInk,Preview;
        internal readonly Color Halo,Sky,Light,Ground;
        internal Brush PreviewText { get { return shades[2]; } }
        readonly Brush[] shades;
        BitmapSource globe,mark,frost;
        internal BitmapSource Logo(bool winter) {
            return winter ? frost ?? (frost=Asset(Control+".festive")) : Mark;
        }
        ImageBrush backdrop;
        // Do not root every decoded 1120px globe for the entire session.
        internal void ReleaseWorld() { backdrop=null; globe=null; }
        internal BitmapSource Globe { get { return globe ?? (globe=Asset(Control+".world")); } }
        internal BitmapSource Mark { get { return mark ?? (mark=Asset(Control+".mark")); } }
        internal ImageBrush Backdrop {
            get {
                if (backdrop==null) {
                    backdrop=new ImageBrush(Globe) { Stretch=Stretch.UniformToFill,
                        AlignmentX=AlignmentX.Center,AlignmentY=AlignmentY.Top };
                    backdrop.Freeze();
                }
                return backdrop;
            }
        }
        // Only statically named PNGs in our own assembly. Close the stream after decoding.
        static BitmapSource Asset(string name) {
            using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("Wavernix.Art."+name)) {
                if (data==null) throw new InvalidDataException("Missing interface image");
                var frame=BitmapFrame.Create(data,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
                frame.Freeze();
                return frame;
            }
        }
        static readonly BitmapSource[,] holidays=new BitmapSource[2,3];
        internal BitmapSource WinterArt(int part) {
            int row=Night ? 0 : 1;
            return holidays[row,part] ?? (holidays[row,part]=Asset("Winter"+row+"."+part));
        }
        static Brush Paint(Color c) {
            var b=new SolidColorBrush(c); b.Freeze(); return b;
        }
        static Color C(string value) { return (Color)ColorConverter.ConvertFromString("#"+value); }
        Skin(int id,string control,string title,bool night,string palette) {
            Id=id; Control=control; titleKey=title; Night=night;
            var colors=palette.Split(' ');
            Ground=C(colors[0]); Halo=C(colors[6]); Sky=C(colors[9]); Light=C(colors[10]);
            shades=new Brush[Roles.Length];
            for(int i=0;i<7;i++) shades[i]=Paint(C(colors[i]));
            shades[7]=Paint(C(night?"10212C":"F3F8FC"));
            shades[8]=Paint(C(night?"F6A2A9":"99233B"));
            Accent=shades[6]; OrbInk=Paint(C(colors[8]));
            var face=new LinearGradientBrush(C(colors[7]),C(colors[1]),85);
            face.Freeze(); Orb=face;
            Preview=night ? shades[1] : shades[5];
        }
        internal void Apply(ResourceDictionary resources) {
            for(int i=0;i<Roles.Length;i++) resources[Roles[i]]=shades[i];
            resources["Halo"]=Halo;
        }
    }
}
