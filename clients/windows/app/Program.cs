using System;
using System.Reflection;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Shell;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using System.Text.RegularExpressions;

[assembly: AssemblyTitle("Wavernix")]
[assembly: AssemblyProduct("Wavernix")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace Wavernix {
    static class Program {
        [STAThread]
        public static int Main(string[] args) {
            try {
                if (args.Length==1 && args[0]=="--check-ui") return UiCheck.Run();
                var exe = Assembly.GetExecutingAssembly().Location;
                var vault = new Vault(System.IO.Path.GetDirectoryName(exe));
                var backend = new WindowsTunnel(exe);
                if (args.Length != 0) {
                    return (int)backend.Manage(args,vault);
                }
                using (var instance = new Mutex(false,@"Local\WhiteVPN.Window.v1")) {
                    try {
                        if (!instance.WaitOne(0)) {
                            MessageBox.Show(Lang.T("Program0"),"Wavernix");
                            return 0;
                        }
                    } catch (AbandonedMutexException) {}
                    try {
                        var app = new Application();
                        var ui = new Desktop(vault,backend);
                        ui.Window.Width = Math.Min(ui.Window.Width,SystemParameters.WorkArea.Width);
                        ui.Window.Height = Math.Min(ui.Window.Height,SystemParameters.WorkArea.Height);
                        ui.Window.WindowState = WindowState.Normal;
                        // Wait for the WPF synchronization context before the first async refresh.
                        ui.Window.ContentRendered += delegate { ui.Start(); };
                        return app.Run(ui.Window);
                    } finally { instance.ReleaseMutex(); }
                }
            } catch (Exception ex) {
                if (args.Length != 0) return (int)Result.Failed;
                MessageBox.Show(Lang.T("Program1")+ex.HResult.ToString("X8"),
                     "Wavernix",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }
    }

    sealed partial class Desktop {
        internal readonly Window Window;
        readonly IProfiles profiles;
        readonly ITunnel tunnel;
        readonly ComboBox selector;
        readonly TextBox label, editor;
        readonly ToggleButton winter;
        readonly DispatcherTimer timer;
        internal readonly Effects effects;
        readonly List<Entry> saved = new List<Entry>();
        Snapshot state = new Snapshot(Stage.Unknown);
        Entry draft, lastStarted;
        bool diagnosing,languageError;
        void Localize(string code,bool persist) {
            var old=Lang.Code;
            Lang.Code=code;
            foreach(var pair in Lang.Values) Window.Resources["L"+pair.Key]=pair.Value;
            foreach(string id in new[]{"Russian","English"}) {
                bool active=(id=="Russian")==(code=="ru");
                Btn(id).SetResourceReference(Control.BackgroundProperty,active?"Tint":"Panel");
                Btn(id).SetResourceReference(Control.ForegroundProperty,active?"Blue":"Muted");
                Btn(id).SetResourceReference(Control.BorderBrushProperty,active?"Blue":"Line");
            }
            Text("AppVersion").Text=Lang.T("Program5")+Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            if(updating!=null) Btn("Updates").Content=Lang.T("Canceled");
            if(!persist) return;
            try { if(profiles!=null) profiles.Language=code; languageError=false; }
            catch { languageError=true; }
            Text("Feedback").Text=Lang.Reword(Text("Feedback").Text,old);
            notice=Lang.Reword(notice,old);
            Btn("Maximize").ToolTip=Lang.T(Window.WindowState==WindowState.Maximized?"Program3":"Main39");
            listDirty=true;
            Theme(skin.Id,false);
        }
        Result? rollback;
        bool filling, dirty, busy, refreshing, ready, closed, manual, editing;
        bool needProfiles, listDirty=true, themeWriteError, winterWriteError;
        bool? roomyLayout;
        string renderedNotice;
        Skin skin=Skin.All[1];
        bool dark { get { return skin.Night; } }
        internal Func<long> Ticks=Stopwatch.GetTimestamp;
        long? waitingSince;
        DateTime verifiedUntil = DateTime.MinValue;
        string notice = "";
        int epoch;
        internal T Get<T>(string id) where T:class {
            var control = Window.FindName(id) as T;
            if (control == null) throw new InvalidDataException("Missing control "+id);
            return control;
        }
        Button Btn(string id) { return Get<Button>(id); }
        TextBlock Text(string id) { return Get<TextBlock>(id); }
        static Brush ColorOf(string color) {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze(); return brush;
        }
        void Show(string id,bool show) { Get<UIElement>(id).Visibility = show ? Visibility.Visible : Visibility.Collapsed; }
        bool Ask(string message) {
            return MessageBox.Show(Window,message,"Wavernix",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        internal Desktop(IProfiles storage,ITunnel backend) {
            profiles=storage; tunnel=backend;
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Wavernix.Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Get<Grid>("Root").SizeChanged += delegate(object sender, SizeChangedEventArgs e) { Fit(e.NewSize); };
            selector=Get<ComboBox>("Profiles"); label=Get<TextBox>("Label"); editor=Get<TextBox>("Editor");
            winter=Get<ToggleButton>("WinterSwitch");
            effects=new Effects(Window,Get<Grid>("Snow"),Get<Border>("Links"),Get<Image>("SmallWorld"),Get<StackPanel>("ProfileCaption"));
            editor.AllowDrop=false;
            foreach(string id in new[]{"KeyClient","KeyHost","KeyPair"}) {
                KeyBox(id).MaxLength=45;
                KeyBox(id).AllowDrop=false;
            }
            DataObject.AddPastingHandler(editor,delegate(object sender,DataObjectPastingEventArgs e) {
                var input=e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (SecretInput(input)) {
                    e.CancelCommand();
                    Text("Feedback").Text=Lang.T("Program2");
                }
            });
            foreach(string tab in new[]{"HomeTab","ProfileTab","EditorTab","SettingsTab"})
                Get<RadioButton>(tab).Checked += delegate { Page(); };
            var chrome=new WindowChrome { CaptionHeight=27, ResizeBorderThickness=new Thickness(5),
                GlassFrameThickness=new Thickness(0), CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false };
            WindowChrome.SetWindowChrome(Window,chrome);
            WindowChrome.SetIsHitTestVisibleInChrome(winter,true);
            foreach(string id in new[]{"Minimize","Maximize","Exit"})
                WindowChrome.SetIsHitTestVisibleInChrome(Btn(id),true);
            Btn("Minimize").Click+=delegate { SystemCommands.MinimizeWindow(Window); };
            Btn("Maximize").Click+=delegate {
                if (Window.WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            };
            Window.StateChanged+=delegate {
                bool full=Window.WindowState==WindowState.Maximized;
                Btn("Maximize").ToolTip=full?Lang.T("Program3"):Lang.T("Main39");
                Get<System.Windows.Shapes.Path>("MaxIcon").Data=Geometry.Parse(full?
                    "M3 3V0H12V9H9 M0 3H9V12H0Z":"M0 0H10V10H0Z");
            };
            Btn("Exit").Click+=delegate { Window.Close(); };
            for (int i=0;i<Skin.All.Length;i++) {
                var tile=Skin.All[i];
                Btn(tile.Control).Click += delegate { Theme(tile.Id,true); };
            }
            Btn("Create").Click+=delegate { AddManual(); };
            Btn("Choose").Click+=delegate { ShowLibrary(); };
            Btn("ProfileEdit").Click+=delegate { if (Selected==null) Open(); else SelectEntry(Selected,true); };
            Btn("ImportHome").Click += delegate { Open(); };
            Btn("ImportEdit").Click += delegate { Open(); };
            Btn("Refresh").Click += async delegate {
                if (busy || refreshing) return;
                if(!rollback.HasValue) notice = "";
                await Refresh();
            };
            Btn("Diagnose").Click += async delegate {
                string report=await Diagnose();
                if (report!=null && !closed) Alert(report);
            };
            Btn("Power").Click += async delegate { await Power(); };
            Btn("Action").Click += async delegate { await Power(); };
            Btn("EditDns").Click+=delegate { NetworkField("DNS"); };
            Btn("SmallMtu").Click+=delegate { NetworkField("MTU"); };
            Btn("Keepalive").Click+=delegate { NetworkField("PersistentKeepalive"); };
            Btn("Check").Click += delegate { Apply(false); };
            Btn("Save").Click += delegate { Apply(true); };
            Btn("Discard").Click += delegate { ShowLibrary(); };
            Btn("Remove").Click += delegate { Delete(); };
            editor.TextChanged += Changed;
            label.TextChanged += Changed;
            selector.SelectionChanged += delegate {
                if (filling) return;
                if (!MayDiscard()) {
                    filling=true; selector.SelectedItem=draft; filling=false;
                } else { notice=""; editing=false; listDirty=true; Fill(Selected); }
            };
            timer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(4) };
            timer.Tick += async delegate { if(Window.WindowState!=WindowState.Minimized) await Refresh(); };
            Window.StateChanged+=async delegate {
                if(timer.IsEnabled && Window.WindowState!=WindowState.Minimized) await Refresh();
            };
            Window.Closed += delegate {
                closed=true;
                if(updating!=null) updating.Cancel();
                epoch++;
                timer.Stop();
                foreach(string id in new[]{"KeyClient","KeyHost","KeyPair"}) KeyBox(id).Clear();
                effects.Dispose();
            };
            int initial=1;
            bool festive=true;
            needProfiles=profiles!=null;
            if (profiles!=null) {
                try { initial=profiles.ThemeId; } catch { themeWriteError=true; }
                try { festive=profiles.NewYear; } catch { winterWriteError=true; }
            }
            string language=null;
            try { if(profiles!=null) language=profiles.Language; } catch { languageError=true; }
            Localize(profiles==null ? "ru" : Lang.Choose(language,System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),false);
            Btn("Russian").Click+=delegate { Localize("ru",true); };
            Btn("English").Click+=delegate { Localize("en",true); };
            Btn("Updates").Click+=async delegate { await Update(); };
            winter.IsChecked=festive;
            winter.Checked+=WinterChanged;
            winter.Unchecked+=WinterChanged;
            Theme(initial,false);
            // The isolated rendering pass never starts a timer or loads a vault.
            if (profiles==null && tunnel==null) SetState(new Snapshot(Stage.Absent));
        }
        internal async void Start() {
            if (timer.IsEnabled || closed || tunnel==null) return;
            var source=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
            if(source!=null) source.AddHook(PowerEvent);
            timer.Start();
            await Refresh();
        }

        IntPtr PowerEvent(IntPtr hwnd,int message,IntPtr code,IntPtr data,ref bool handled) {
            if(message==0x218 && (code.ToInt64()==18 || code.ToInt64()==7)) {
                InvalidateAfterResume();
                Window.Dispatcher.BeginInvoke(new Action(async delegate {await Refresh();}));
            }
            return IntPtr.Zero;
        }
        internal void InvalidateAfterResume() {
            waitingSince=null;
            verifiedUntil=DateTime.MinValue;
            if(closed || busy || !ready) return;
            epoch++;
            rollback=null;
            notice="";
            SetState(new Snapshot(Stage.Unknown));
        }
        void Page() {
            bool home=Get<RadioButton>("HomeTab").IsChecked==true;
            bool profile=Get<RadioButton>("ProfileTab").IsChecked==true;
            Show("Home",home);
            Show("Sky",home);
            Show("Profile",profile);
            Show("Edit",Get<RadioButton>("EditorTab").IsChecked==true);
            Show("Settings",Get<RadioButton>("SettingsTab").IsChecked==true);
            // Set the brush only on the active page, never on a shared root.
            Get<Border>("GlobeArea").Background=home ? skin.Backdrop : null;
            Get<Image>("SmallWorld").Source=profile ? skin.Globe : null;
            bool accents=!home && winter.IsChecked==true;
            Show("WinterPines",accents);
            Show("ProfileSnow",accents);
            Show("LibrarySnow",accents);
            Show("DraftSnow",accents);
            Show("SettingsSnow",accents);
            bool festive=home && winter.IsChecked==true;
            Show("HolidayLayer",festive);
            Show("HomeTree",festive);
            effects.Apply(skin,winter.IsChecked==true,profile);
            Get<Image>("Snowfall").Source=festive ? skin.WinterArt(0) : null;
            Get<Image>("WinterLeft").Source=festive ? skin.WinterArt(1) : null;
            Get<Image>("WinterRight").Source=festive ? skin.WinterArt(2) : null;
            EnsureList();
        }
        void WinterChanged(object sender,RoutedEventArgs e) {
            if (profiles!=null) {
                try { profiles.NewYear=winter.IsChecked==true; winterWriteError=false; }
                catch { winterWriteError=true; }
            }
            UpdateLogo();
            Page();
            AppearanceNote();
        }
        void AppearanceNote() {
            bool failed=themeWriteError || winterWriteError || languageError;
            Text("ThemeHeading").Text=failed ? Lang.T("Program6") : Lang.T("Main31");
            Text("ThemeHeading").ToolTip=failed ? Lang.T("Program8") : null;
            Text("ThemeNote").Text=failed ? Lang.T("Program9") : Lang.T("Program10")+skin.Title+"»";
            Show("ThemeNote",roomyLayout==true);
        }
        void Fit(Size size) {
            if (size.Width<1 || size.Height<1) return;
            // Use native text metrics at the reference size. Only shrink below the
            // minimum layout, or enlarge on very large displays, with the same X/Y scale.
            double fit=Math.Min(size.Width/750.0,size.Height/450.0);
            double scale=fit<1 ? fit : Math.Min(1.25,Math.Max(1,Math.Floor(Math.Min(size.Width/1100.0,size.Height/700.0)*20)/20));
            var surface=Get<Grid>("Surface");
            if (Math.Abs(surface.LayoutTransform.Value.M11-scale)>.0001)
                surface.LayoutTransform=scale==1 ? Transform.Identity : new ScaleTransform(scale,scale);
            WindowChrome.GetWindowChrome(Window).CaptionHeight=Math.Max(0,38*scale-5);
            bool roomy=size.Width/scale>=930 && size.Height/scale>=625;
            if (roomyLayout==roomy) return;
            roomyLayout=roomy;
            AppearanceNote();
            Get<StackPanel>("StatePanel").Margin=new Thickness(0,0,0,roomy?42:18);
            Get<DockPanel>("Footer").Margin=roomy?new Thickness(4,12,0,24):new Thickness(4,6,0,11);
            Get<Border>("ProfileCard").Padding=roomy?new Thickness(20):new Thickness(15,12,15,12);
            Get<Grid>("Profile").Margin=Get<Grid>("Edit").Margin=Get<Grid>("Settings").Margin=
                roomy?new Thickness(32,31,32,32):new Thickness(20,15,20,15);
            Get<System.Windows.Controls.Primitives.UniformGrid>("ThemeChoices").Height=roomy?90:59;
            Get<Border>("About").Padding=roomy?new Thickness(22,15,22,15):new Thickness(14,9,14,9);
            for (int i=1;i<=4;i++) {
                Text("Step"+i).FontSize=roomy?17:14;
                Text("Step"+i).LineHeight=roomy?23:17;
                ((DockPanel)Text("Step"+i).Parent).Margin=new Thickness(0,0,0,roomy?10:2);
            }
        }
        void UpdateLogo() {
            var icon=skin.Logo(winter.IsChecked==true);
            Get<Image>("Mark").Source=icon;
            Window.Icon=icon;
            foreach(var tile in Skin.All)
                Btn(tile.Control).Tag=tile.Logo(winter.IsChecked==true);
        }
        void Theme(int id,bool persist) {
            if(skin.Id!=id) skin.ReleaseWorld();
            skin=Skin.FromId(id);
            skin.Apply(Window.Resources);
            UpdateLogo();
            foreach(var tile in Skin.All) {
                var button=Btn(tile.Control);
                button.Content=tile.Title;
                button.ToolTip=skin==tile ? tile.Title+Lang.T("Program11") : tile.Title;
                button.BorderBrush=skin==tile ? skin.Accent : (Brush)Window.Resources["Line"];
                button.Background=tile.Preview;
                button.Foreground=tile.PreviewText;
            }
            Page();
            Render();
            if(persist && profiles!=null) {
                try { profiles.ThemeId=skin.Id; themeWriteError=false; }
                catch { themeWriteError=true; }
            }
            AppearanceNote();
        }
        void ShowLibrary() {
            if (!MayDiscard()) return;
            editing=false;
            Fill(Selected);
            Get<RadioButton>("EditorTab").IsChecked=true;
        }
        void SelectEntry(Entry item,bool edit) {
            if (busy || Live || !MayDiscard()) return;
            editing=edit;
            Bind(item);
            Get<RadioButton>(edit ? "EditorTab" : "HomeTab").IsChecked=true;
        }
        void EnsureList() {
            if (!listDirty || Get<Grid>("Edit").Visibility!=Visibility.Visible ||
                Get<Grid>("Library").Visibility!=Visibility.Visible) return;
            listDirty=false;
            var list=Get<StackPanel>("List");
            list.Children.Clear();
            foreach (var value in saved) {
                Entry item=value;
                var row=new DockPanel {Margin=new Thickness(0,0,0,5)};
                var change=new Button {Content=Lang.T("Program12"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,0,0),Padding=new Thickness(10,0,10,0)};
                change.Click+=delegate { SelectEntry(item,true); };
                DockPanel.SetDock(change,Dock.Right);
                row.Children.Add(change);
                var title=new TextBlock {
                    Text=(Selected==item?"✓  ":"")+item.Name,
                    FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis
                };
                var server=new TextBlock {Text=item.Profile.Endpoint,FontSize=15,Margin=new Thickness(0,3,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
                server.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                var panel=new StackPanel {Margin=new Thickness(0,8,0,8)};
                panel.Children.Add(title);
                panel.Children.Add(server);
                var select=new Button {Content=panel,HorizontalContentAlignment=HorizontalAlignment.Left,
                    ToolTip=Lang.T("Program13")+item.Name+"»\n"+item.Profile.Endpoint};
                select.SetResourceReference(Control.BackgroundProperty,Selected==item?"Tint":"Page");
                select.SetResourceReference(Control.ForegroundProperty,Selected==item?"Blue":"Ink");
                select.Click+=delegate { SelectEntry(item,false); };
                row.Children.Add(select);
                list.Children.Add(row);
            }
            Show("NoDraft",saved.Count==0);
        }
        PasswordBox KeyBox(string name) { return Get<PasswordBox>(name); }
        void AddManual() {
            if (Live || busy || !MayDiscard()) return;
            Fill(null);
            filling=true;
            manual=editing=true;
            label.Text=Lang.T("Program14");
            editor.Text="[Interface]\r\nAddress = \r\nDNS = \r\n\r\n[Peer]\r\nEndpoint = \r\nAllowedIPs = ";
            filling=false;
            dirty=true;
            Render();
            label.Focus(); label.SelectAll();
        }
        internal static bool SecretInput(string input) {
            return input==null || input.Length>Config.Limit ||
                Regex.IsMatch(input,@"(?i)(PrivateKey|PresharedKey|PublicKey)\s*=|[a-z0-9+/]{43}=");
        }
        Config ParseManual() {
            if(!Config.IsKey(KeyBox("KeyClient").Password) || !Config.IsKey(KeyBox("KeyHost").Password) ||
               (KeyBox("KeyPair").Password.Length!=0 && !Config.IsKey(KeyBox("KeyPair").Password)))
                throw new Problem(Lang.T("Program15"));
            if(System.Text.RegularExpressions.Regex.IsMatch(editor.Text,@"(?im)^\s*(PrivateKey|PresharedKey|PublicKey)\s*="))
                throw new Problem(Lang.T("Program15"));
            var text=new System.Text.StringBuilder();
            foreach(string raw in editor.Text.Split('\n')) {
                string line=raw.Split('#')[0].Trim();
                if (line=="DNS =") continue;
                text.AppendLine(line);
                if (line=="[Interface]") text.Append("PrivateKey = ").AppendLine(KeyBox("KeyClient").Password);
                if (line=="[Peer]") {
                    text.Append("PublicKey = ").AppendLine(KeyBox("KeyHost").Password);
                    if (KeyBox("KeyPair").SecurePassword.Length>0)
                        text.Append("PresharedKey = ").AppendLine(KeyBox("KeyPair").Password);
                }
            }
            return Config.Parse(text.ToString());
        }

        Entry Selected { get { return selector.SelectedItem as Entry; } }
        bool Live { get { return state.State==Stage.AdapterActive || state.State==Stage.Running || state.State==Stage.Starting || state.State==Stage.Stopping; } }
        bool MayDiscard() { return !dirty || Ask(Lang.T("Program16")); }
        void Bind(Entry selected) {
            listDirty=true;
            filling=true;
            selector.ItemsSource=saved.ToArray();
            selector.SelectedItem=selected;
            filling=false;
            Fill(Selected);
        }
        void Fill(Entry item) {
            filling=true;
            manual=false;
            KeyBox("KeyClient").Clear(); KeyBox("KeyHost").Clear(); KeyBox("KeyPair").Clear();
            draft=item;
            dirty=false;
            label.Text=item == null ? "" : item.Name;
            editor.Text=item == null ? "" : item.Profile.Visible;
            Text("Feedback").Text=item == null ? "" : item.Profile.Warnings;
            filling=false;
            Render();
        }
        void Changed(object sender,TextChangedEventArgs e) {
            if (filling || (draft==null && !manual)) return;
            dirty=true;
            Text("Feedback").Text=Lang.T("Program17");
            Render();
        }
        internal void SetDraft(string name, Config config) {
            var candidate = new Entry(Guid.NewGuid().ToString("N"),name,config);
            editing=true;
            Fill(candidate);
            dirty=true;
            Get<RadioButton>("EditorTab").IsChecked=true;
            Render();
        }
        void Open() {
            if (busy || Live || !MayDiscard()) return;
            var dialog = new Microsoft.Win32.OpenFileDialog {
                Title=Lang.T("Program18"), Filter=Lang.T("Program19"),
                Multiselect=false, CheckFileExists=true, DereferenceLinks=false
            };
            if (dialog.ShowDialog(Window)!=true) return;
            try {
                Config profile = LocalFiles.Import(dialog.FileName);
                var baseName=System.IO.Path.GetFileNameWithoutExtension(dialog.FileName).Trim();
                if (String.IsNullOrEmpty(baseName) || baseName.Length>40 ||
                    !System.Text.RegularExpressions.Regex.IsMatch(baseName,@"\A[\p{L}\p{N}][\p{L}\p{N} ._()\-]*\z"))
                    baseName=Lang.T("Main1");
                SetDraft(baseName,profile);
            } catch (Problem e) { Alert(e.Message); }
            catch { Alert(Lang.T("Program21")); }
        }
        void Alert(string s) { MessageBox.Show(Window,s,"Wavernix",MessageBoxButton.OK,MessageBoxImage.Information); }
        // Only edit the current, validated redacted draft. Never read or replace
        // the key fields. Saving and starting the tunnel remain separate actions.
        void NetworkField(string key) {
            if (busy || Live || !editing || draft==null || manual) return;
            try {
                draft.Profile.Edit(editor.Text);
                bool mtu=key=="MTU", keep=key=="PersistentKeepalive";
                string replacement=mtu ? "1280" : keep ? "25" : "";
                string source=editor.Text;
                var field=Regex.Match(source,@"(?im)^[ \t]*"+key+@"[ \t]*=[ \t]*(?<value>[^#\r\n]*)");
                if (field.Success) {
                    var value=field.Groups["value"];
                    editor.Select(value.Index,value.Value.TrimEnd().Length);
                    if (mtu || keep) {
                        int old=Int32.Parse(value.Value.Trim());
                        if (keep && old>0) {
                            Text("Feedback").Text=Lang.T("Program22");
                            return;
                        }
                        if (mtu && old<=1280) {
                            Text("Feedback").Text=Lang.T("Program23");
                            return;
                        }
                        editor.SelectedText=replacement;
                    }
                } else {
                    var header=Regex.Match(source,@"(?m)^[ \t]*\["+(keep?"Peer":"Interface")+@"\][^\n]*\n");
                    if (!header.Success) throw new Problem(Lang.T("Program24"));
                    string line=key+" = "+replacement;
                    int offset=header.Index+header.Length;
                    editor.Select(offset,0);
                    editor.SelectedText=line+"\r\n";
                    editor.Select(offset+line.Length,0);
                }
                editor.Focus();
                editor.ScrollToLine(Math.Max(0,editor.GetLineIndexFromCharacterIndex(editor.SelectionStart)));
                Text("Feedback").Text=keep ? Lang.T("Program25") : mtu ? Lang.T("Program26") :
                    Lang.T("Program27");
            } catch (Problem p) { Text("Feedback").Text=p.Message; }
        }
        void Apply(bool save) {
            if (busy || Live || (draft==null && !manual)) return;
            try {
                var item = new Entry(manual?Guid.NewGuid().ToString("N"):draft.Id,
                    label.Text.Trim(),manual?ParseManual():draft.Profile.Edit(editor.Text));
                if (saved.Any(p=>p.Id!=item.Id && String.Equals(p.Name,item.Name,StringComparison.OrdinalIgnoreCase)))
                    throw new Problem(Lang.T("Program28"));
                if (!save) { Text("Feedback").Text=Lang.T("Program29")+item.Profile.Warnings; return; }
                if (saved.Count >= 256 && !saved.Any(p=>p.Id==item.Id)) throw new Problem(Lang.T("Program30"));
                profiles.Save(item);
                saved.RemoveAll(p=>p.Id==item.Id);
                saved.Add(item);
                notice=Lang.T("Program31")+item.Profile.Warnings;
                editing=false;
                Bind(item);
                Get<RadioButton>("HomeTab").IsChecked=true;
                Render();
            } catch (Problem p) { Text("Feedback").Text=p.Message; }
            catch { Text("Feedback").Text=Lang.T("Program32"); }
        }
        void Delete() {
            if (busy || Live || draft==null || !saved.Contains(draft)) return;
            if (!Ask(Lang.T("Program33")+draft.Name+Lang.T("Program34"))) return;
            try {
                profiles.Remove(draft.Id);
                saved.Remove(draft);
                notice=Lang.T("Program35");
                editing=false;
                Bind(saved.FirstOrDefault());
            } catch { Text("Feedback").Text=Lang.T("Program36"); }
        }

        internal async Task Refresh() {
            if (busy || refreshing || closed || tunnel==null) return;
            int token=epoch;
            refreshing=true;
            try {
                if (needProfiles) {
                    // This first refresh follows ContentRendered. The UI remains responsive
                    // while the vault decrypts profiles. No profile action is enabled yet.
                    int skipped=0;
                    List<Entry> items;
                    try { items=await Task.Run(()=>profiles.Load(out skipped)); }
                    catch {
                        items=new List<Entry>();
                        notice=Lang.T("Program37");
                    }
                    if (closed) return;
                    if (skipped!=0) notice=Lang.T("Program38");
                    needProfiles=false;
                    saved.AddRange(items);
                    Bind(saved.FirstOrDefault());
                }
                Snapshot snapshot;
                try { snapshot=await Task.Run(()=>tunnel.Inspect()); }
                catch { snapshot=new Snapshot(Stage.Unknown); }
                if (!closed && token==epoch) SetState(snapshot);
            } finally { refreshing=false; }
        }
        internal void SetState(Snapshot snapshot) {
            // Running text includes the age of the last handshake. Always update it.
            if(ready && snapshot.State==Stage.Running && state.State==Stage.Running && snapshot.Handshake<0 &&
                state.Handshake<0 && verifiedUntil==DateTime.MinValue && renderedNotice==notice) return;
            if (ready && snapshot.State!=Stage.Running && snapshot.State==state.State &&
                renderedNotice==notice) return;
            if (ready && snapshot.State!=state.State) {
                epoch++;
                if (notice==Wire.Explain(Result.Pending) || notice==Wire.Explain(Result.TimedOut)) notice="";
            }
            if(rollback.HasValue && snapshot.State!=Stage.Absent) {
                rollback=null;
                notice="";
            }
            ready=true;
            state=snapshot;
            if ((snapshot.State!=Stage.Running || snapshot.Handshake>0) && notice==Wire.Explain(Result.Awaiting)) notice="";
            if (snapshot.State!=Stage.Running) { lastStarted=null; verifiedUntil=DateTime.MinValue; }
            Render();
        }
        internal async Task<string> Diagnose() {
            if (busy || diagnosing || !ready || closed || tunnel==null) return null;
            if (state.State==Stage.Absent && rollback.HasValue) return Wire.LastAttempt(rollback.Value);
            if (state.State!=Stage.Running) return null;
            diagnosing=true;
            int token=epoch;
            Render();
            try {
                var report=await Task.Run(()=>tunnel.Diagnose());
                if (closed || token!=epoch || state.State!=Stage.Running) return null;
                if (notice==Wire.Explain(Result.Awaiting) && report.Reply!=Result.Canceled) notice="";
                if (report.Reply==Result.Recent) verifiedUntil=DateTime.UtcNow.AddSeconds(30);
                else if (report.Reply==Result.NoReply || report.Reply==Result.Stale || report.Reply==Result.Clock)
                    verifiedUntil=DateTime.MinValue;
                return report.Report;
            } catch { return Lang.T("Program39"); }
            finally { diagnosing=false; if (!closed) Render(); }
        }
        internal async Task Power() {
            if (busy || !ready || closed || tunnel==null) return;
            if (state.State==Stage.Unknown || state.State==Stage.AdapterActive) { notice=""; await Refresh(); return; }
            bool start=state.State==Stage.Absent;
            if (start && dirty) { Get<RadioButton>("EditorTab").IsChecked=true; return; }
            if (start && Selected==null) { Open(); return; }
            if (!start && state.State!=Stage.Running && state.State!=Stage.Stopped) return;
            var target=Selected;
            busy=true;
            epoch++;
            rollback=null;
            notice=start && target.Profile.DefaultRoute ?
                Lang.T("Program40") :
                Lang.T("Program41");
            try {
                state=new Snapshot(start ? Stage.Starting : Stage.Stopping);
                Render();
                Result result=await Task.Run(()=>tunnel.Change(start ? target.Id : null,start));
                if (closed) return;
                Snapshot check=await Task.Run(()=>tunnel.Inspect());
                if (closed) return;
                bool done=result==Result.Done || result==Result.Handshake || result==Result.Awaiting || result==Result.NoStats;
                if(Wire.IsRollback(result)) {
                    if(start && check.State==Stage.Absent) rollback=result;
                    else result=Result.RollbackFailed;
                }
                if (done && start && check.State==Stage.Running) lastStarted=target;
                verifiedUntil=result==Result.Handshake && start && check.State==Stage.Running ? DateTime.UtcNow.AddSeconds(60) : DateTime.MinValue;
                notice=(result==Result.Awaiting && check.Handshake>0) ? "" : Wire.Explain(result);
                if (start && result==Result.NoStats) notice=Lang.T("Program42");
                if (done && ((start && check.State!=Stage.Running) || (!start && check.State!=Stage.Absent)))
                    notice=Lang.T("Program43");
                state=check;
            } catch {
                state=new Snapshot(Stage.Unknown);
                notice=Lang.T("Program44");
            } finally { busy=false; if (!closed) Render(); }
        }
        void Render() {
            Btn("Exit").ToolTip=dirty ? Lang.T("Program45") : busy ? Lang.T("Program46") :
                Live ? Lang.T("Program47") : Lang.T("Main41");
            if(rollback.HasValue && notice!=Wire.Explain(rollback.Value)) rollback=null;
            bool rolledBack=rollback.HasValue && state.State==Stage.Absent;
            renderedNotice=notice;
            string title=Lang.T("Program49"), detail=Lang.T("Program50"), action=Lang.T("Main7");
            if (needProfiles) { title=Lang.T("Program52"); detail=Lang.T("Program53"); }
            string dot="#A4B5C3", info=notice;
            bool enabled=false, stop=false;
            if (state.State!=Stage.Running || state.Handshake!=0) waitingSince=null;
            if (ready) switch(state.State) {
                case Stage.Absent:
                    title=rolledBack ? Lang.T("Program54") : Lang.T("Program55");
                    detail=rolledBack ? Lang.T("Program56") : Selected==null ? Lang.T("Program57") : Lang.T("Program58");
                    action=dirty ? Lang.T("Program59") : Selected==null ? Lang.T("Main6") : Lang.T("Main7");
                    if (info.Length==0) info=Selected==null ?
                        Lang.T("Program61") :
                        Selected.Profile.Warnings+(Selected.Profile.DefaultRoute ? Lang.T("Program62") : Lang.T("Program63"));
                    enabled=true; break;
                case Stage.Running:
                    title=Lang.T("Program64");
                    dot="#DEB87D";
                    detail=Lang.T("Program65");
                    if (state.Handshake==0 && !waitingSince.HasValue) waitingSince=Ticks();
                    if (waitingSince.HasValue && Ticks()-waitingSince.Value>=20L*Stopwatch.Frequency) {
                        title=Lang.T("Program66");
                        detail=Lang.T("Program67");
                        if (info.Length==0 || info==Wire.Explain(Result.Awaiting))
                            info=Lang.T("Program68");
                    } else if (state.Handshake<0 && info==Wire.Explain(Result.Awaiting)) {
                        detail=Lang.T("Program69");
                    } else if (state.Handshake<0 && DateTime.UtcNow<verifiedUntil) {
                        dot="#69C4A5"; detail=Lang.T("Program70");
                    } else if (state.Handshake==0) detail=Lang.T("Program71");
                    else if (state.Handshake>0) {
                        long age=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-state.Handshake;
                        if (age>=0 && age<=180) {
                            dot="#69C4A5"; title=Lang.T("Program72"); detail=Lang.T("Program73")+age+Lang.T("Program74");
                        } else if (age>180) detail=Lang.T("Program75")+(age/60)+Lang.T("Program76");
                    }
                    if (info.Length==0 && lastStarted!=null && lastStarted.Profile.DnsWarning!=null)
                        info=lastStarted.Profile.DnsWarning+Lang.T("Program77");
                    if (info.Length==0) info=Lang.T("Program78");
                    enabled=stop=true; action=Lang.T("Program79"); break;
                case Stage.Stopped:
                    title=Lang.T("Program80"); detail=Lang.T("Program81"); enabled=stop=true; action=Lang.T("Program82"); break;
                case Stage.Starting:
                    title=Lang.T("Program83"); action=Lang.T("Program84");
                    if(busy && Selected!=null && Selected.Profile.DefaultRoute)
                        detail=Lang.T("Program85");
                    break;
                case Stage.Stopping: title=Lang.T("Program86"); action=Lang.T("Program87"); break;
                case Stage.Unavailable:
                    title=Lang.T("Program88"); detail=Lang.T("Program89");
                    if (info.Length==0) info=Lang.T("Program90");
                    action=Lang.T("Program91"); break;
                case Stage.AdapterActive:
                    title=Lang.T("Program92"); detail=Lang.T("Program93");
                    action=Lang.T("Program94"); enabled=true;
                    info=Lang.T("Program95");
                    break;
                case Stage.Conflict: title=Lang.T("Program96"); detail=Lang.T("Program97"); action=Lang.T("Program98"); break;
                default:
                    title=Lang.T("Program99"); detail=Lang.T("Program100");
                    action=Lang.T("Program94"); enabled=true;
                    if (info.Length==0) info=Lang.T("Program101");
                    break;
            }
            Text("StateTitle").Text=title;
            Text("StateDetail").Text=detail;
            Get<Ellipse>("StateDot").Fill=ColorOf(!dark && dot=="#A4B5C3" ? "#6A8190" : dot);
            Text("Message").Text=info.Trim();
            Text("PowerLabel").Text=action;
            Btn("Power").Background=stop ? (Brush)Window.Resources["Panel"] : skin.Orb;
            Get<System.Windows.Shapes.Path>("PowerMark").Stroke=stop ? skin.Accent : skin.OrbInk;
            Btn("Power").ToolTip=Btn("Action").ToolTip=state.State==Stage.Absent && Selected!=null && !dirty ?
                Lang.T("Program102") : action;
            Btn("Action").Background=stop ? ColorOf(dark?"#8D3747":"#AE3546") : skin.Accent;
            Btn("Action").Foreground=(!enabled || busy) ? (Brush)Window.Resources["Ink"] :
                stop ? (Brush)ColorOf("#F2F4F6") : (Brush)Window.Resources["Contrast"];
            Btn("Power").IsEnabled=Btn("Action").IsEnabled=enabled && !busy;
            bool managed=ready && (Live || state.State==Stage.Stopped || state.State==Stage.Unknown);
            bool editable=ready && !Live && !busy;
            selector.IsEnabled=ready && !managed && saved.Count>0;
            Show("Loaded",Selected!=null && !managed);
            Show("EmptyText",Selected==null || managed);
            Show("ProfileLabel",Selected==null || managed);
            Text("ProfileLabel").Text=managed ? Lang.T("Program103") : Lang.T("Main1");
            Text("EmptyText").Text=managed ? (lastStarted==null ? Lang.T("Program104") : Lang.T("Program105")+lastStarted.Name)
                : !ready ? Lang.T("Program106") : Lang.T("Program107");
            Text("Endpoint").Text=Selected==null ? "" : Selected.Profile.Endpoint;
            Text("Endpoint").ToolTip=Text("Endpoint").Text;
            selector.ToolTip=Selected==null ? null : Selected.Name;
            Show("ImportHome",editable && (Selected!=null || state.State!=Stage.Absent));
            Btn("ImportEdit").IsEnabled=Btn("Create").IsEnabled=editable;
            Get<StackPanel>("List").IsEnabled=editable;
            Btn("Refresh").IsEnabled=ready && !busy;
            Show("Diagnose",ready && (state.State==Stage.Running || rolledBack));
            Btn("Diagnose").ToolTip=rolledBack ? Lang.T("Program108") :
                Lang.T("Main10");
            Btn("Diagnose").IsEnabled=!busy && !diagnosing;
            Btn("Diagnose").Content=diagnosing ? Lang.T("Program110") : Lang.T("Main9");
            Text("NoDraft").Text=needProfiles ? Lang.T("Program112") : Lang.T("Main14");
            Entry item=Selected;
            Text("ProfileTitle").Text=needProfiles ? Lang.T("Program112") : item==null ? Lang.T("Program114") : item.Name;
            Text("ProfileHint").Text=needProfiles ? "" : item==null ? Lang.T("Program115") : Lang.T("Program116");
            Text("HostInfo").Text=item==null?"—":item.Profile.Endpoint;
            Text("DnsInfo").Text=item==null?"—":item.Profile.Dns;
            Text("RoutesInfo").Text=item==null?"—":item.Profile.Routes;
            foreach(string key in new[]{"HostInfo","DnsInfo","RoutesInfo","ProfileTitle"}) Text(key).ToolTip=Text(key).Text;
            Btn("ProfileEdit").Content=item==null?Lang.T("Main6"):Lang.T("Program117");
            Btn("ProfileEdit").IsEnabled=editable;
            Text("EditTitle").Text=manual ? Lang.T("Main15") : Lang.T("Main18");
            Text("Guide").Text=dirty ? Lang.T("Program120") :
                manual ? Lang.T("Program121") : Lang.T("Program122");
            Show("Library",!editing || !editable);
            Show("Draft",editing && editable);
            Show("Keys",manual);
            Show("NetworkFields",!manual && editable && editing);
            Show("Remove",!manual && editable && draft!=null && saved.Contains(draft));
            EnsureList();
        }
    }
}
