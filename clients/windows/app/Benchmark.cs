using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wavernix {
    // Built separately. Every sample is a fresh process with no service and no vault.
    static class Benchmark {
        static void Render(Desktop ui) {
            var root=(FrameworkElement)ui.Window.Content;
            var size=new Size(ui.Window.Width,ui.Window.Height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var image=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            image.Render(root);
        }
        [STAThread] static int Main() {
            var process=Process.GetCurrentProcess();
            var cpu=process.TotalProcessorTime;
            var clock=Stopwatch.StartNew();
            var app=new Application();
            var ui=new Desktop(null,null);
            Render(ui);
            long first=clock.ElapsedMilliseconds;
            clock.Restart();
            foreach (var skin in Skin.All) {
                ui.Get<RadioButton>("SettingsTab").IsChecked=true;
                Render(ui);
                ui.Get<Button>(skin.Control).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ui.Get<RadioButton>("HomeTab").IsChecked=true;
                Render(ui);
            }
            long themes=clock.ElapsedMilliseconds;
            clock.Restart();
            for(int n=0;n<1000;n++) ui.SetState(new Snapshot(Stage.Absent));
            Console.WriteLine("first_ms={0} five_themes_ms={1} same_state_1000_ms={2}",first,themes,clock.ElapsedMilliseconds);
            process.Refresh();
            Console.WriteLine("cpu_ms={0:F0} peak_ws_mib={1:F1}",(process.TotalProcessorTime-cpu).TotalMilliseconds,process.PeakWorkingSet64/1048576.0);
            app.Shutdown();
            return 0;
        }
    }
}
