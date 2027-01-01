using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wavernix {
    // Exercise the exact embedded UI. Only an empty, offline window can reach this path.
    // Send PNGs to the build process, never open a file chosen on the command line.
    static class UiCheck {
        // WM_GETICON on our own hidden HWND only. Check both shell icon sizes.
        [DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true)]
        static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr size,IntPtr data);
        static string WindowPixels(IntPtr hwnd,int size) {
            var icon=SendMessage(hwnd,0x7f,new IntPtr(size),IntPtr.Zero);
            if(icon==IntPtr.Zero) return "";
            var pixels=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            int stride=(pixels.PixelWidth*pixels.Format.BitsPerPixel+7)/8;
            var bytes=new byte[stride*pixels.PixelHeight];
            pixels.CopyPixels(bytes,stride,0);
            return Convert.ToBase64String(bytes);
        }
        internal static int Run() {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var ui=new Desktop(null,null);
            var window=ui.Window;
            try {
                var brand=ui.Get<TextBlock>("Brand");
                if(window.Title!="Wavernix" || new TextRange(brand.ContentStart,brand.ContentEnd).Text!="Wavernix") return 12;
                window.ShowInTaskbar=false;
                window.ShowActivated=false;
                var hwnd=new WindowInteropHelper(window).EnsureHandle();
                if (hwnd==IntPtr.Zero) return 2;
                var small=new HashSet<string>();
                var large=new HashSet<string>();
                var root=(FrameworkElement)window.Content;
                var size=new Size(window.Width,window.Height);
                var tabs=new[]{"HomeTab","ProfileTab","EditorTab","SettingsTab","HomeTab","SettingsTab","ProfileTab","EditorTab"};
                var pages=new[]{"Home","Profile","Edit","Settings","Home","Settings","Profile","Edit"};
                var winter=ui.Get<ToggleButton>("WinterSwitch");
                using (var output=new BinaryWriter(Console.OpenStandardOutput())) {
                    foreach (var skin in Skin.All) {
                        ui.Get<RadioButton>("SettingsTab").IsChecked=true;
                        winter.IsChecked=true;
                        ui.Get<Button>(skin.Control).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (window.Icon!=skin.Logo(true) || ui.Get<Image>("Mark").Source!=window.Icon ||
                            ui.Get<Run>("BrandAccent").Foreground!=skin.Accent) return 3;
                        for(int n=0;n<tabs.Length;n++) {
                            if(n==4) winter.IsChecked=false;
                            ui.Get<RadioButton>(tabs[n]).IsChecked=true;
                            if(n==0 || n==4) {
                                if(!small.Add(WindowPixels(hwnd,0)) || small.Contains("")) return 10;
                                if(!large.Add(WindowPixels(hwnd,1)) || large.Contains("")) return 11;
                            }
                            root.Measure(size);
                            root.Arrange(new Rect(size));
                            root.UpdateLayout();
                            if (ui.Get<TextBlock>("ProductLabel").Text!="Wavernix VPN" ||
                                ui.Get<TextBlock>("AppVersion").Text!="Версия 1.1.0") return 13;
                            if(window.Icon!=skin.Logo(n<4) || ui.Get<Image>("Mark").Source!=window.Icon ||
                                (ui.effects.Fall!=null)!=(n<4) || (ui.Get<Border>("Links").Background!=null)!=(pages[n]=="Profile")) return 9;
                            if (ui.Get<Grid>(pages[n]).Visibility!=Visibility.Visible ||
                                (ui.Get<Border>("GlobeArea").Background!=null)!=(pages[n]=="Home") ||
                                (ui.Get<Image>("SmallWorld").Source!=null)!=(pages[n]=="Profile")) return 4;
                            if ((ui.Get<Grid>("HolidayLayer").Visibility==Visibility.Visible)!=(n==0)) return 5;
                            if ((ui.Get<Viewbox>("WinterPines").Visibility==Visibility.Visible)!=(n>0 && n<4)) return 8;
                            foreach(string part in new[]{"Snowfall","WinterLeft","WinterRight"})
                                if ((ui.Get<Image>(part).Source!=null)!=(n==0)) return 6;
                            var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
                            bitmap.Render(root);
                            var png=new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(bitmap));
                            using (var data=new MemoryStream()) {
                                png.Save(data);
                                output.Write((int)data.Length);
                                output.Write(data.GetBuffer(),0,(int)data.Length);
                            }
                        }
                    }
                }
                return 0;
            } finally { window.Close(); app.Shutdown(); }
        }
    }
}
