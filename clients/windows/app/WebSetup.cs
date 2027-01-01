using System;
using System.IO;
using System.Net;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Wavernix {
    [Flags] internal enum Missing { None=0, Framework=1, WireGuard=2 }

    // Only the optional web installer includes this code. Never accept URLs, hashes or commands from argv.
    internal static class WebSetup {
        // Microsoft dotnet-framework-docker manifest.versions.json, 4.8|url
        internal const string NetUrl="https://download.visualstudio.microsoft.com/download/pr/2d6bb6b2-226a-4baa-bdec-798822606ff1/8494001c276a4b96804cde7829c04d7f/ndp48-x86-x64-allos-enu.exe";
        // Microsoft winget-pkgs: WireGuard.WireGuard 1.1.1, x64 only
        internal const string WgUrl="https://download.wireguard.com/windows-client/wireguard-amd64-1.1.1.msi";
        internal const string WgHash="7BFED60AD61B785C914B38B61555A975488E1D3EC472DBFB2FCDF498FCA75242";
        internal static Missing Plan(int release,bool manager,bool tool) {
            return (release>=528040 ? Missing.None : Missing.Framework) |
                   (manager && tool ? Missing.None : Missing.WireGuard);
        }
        internal static Missing Detect() {
            int release;
            using(var hklm=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry32))
            using(var key=hklm.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                release=key==null ? 0 : (int)key.GetValue("Release",0);
            string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if(!Path.IsPathRooted(root)) throw new IOException();
            return Plan(release,File.Exists(Path.Combine(root,@"WireGuard\wireguard.exe")),
                        File.Exists(Path.Combine(root,@"WireGuard\wg.exe")));
        }
        static string Name(Missing item) {
            if(item==Missing.Framework) return ".NET Framework 4.8";
            if(item==Missing.WireGuard) return "WireGuard 1.1.1 x64";
            throw new ArgumentOutOfRangeException();
        }
        internal static string Explain(Missing plan) {
            if(plan==Missing.None) return "";
            return "\n\n"+Lang.T("WebConsent")+
                ((plan&Missing.Framework)!=0 ? "\n• "+Name(Missing.Framework)+"  (Microsoft)" : "")+
                ((plan&Missing.WireGuard)!=0 ? "\n• "+Name(Missing.WireGuard)+"  (wireguard.com)" : "")+
                "\n\n"+Lang.T("WebUac");
        }
        internal static int Run(Missing approved,Func<Missing> detect,Func<Missing,int> install) {
            foreach(var item in new[]{Missing.Framework,Missing.WireGuard}) {
                var current=detect();
                if((current & ~approved)!=0) return -1;
                if((current & item)==0) continue;
                int code=install(item);
                if(code==3010 || code==1641) return 3010;
                if(code==1602 || code==1223) return 2;
                if(code!=0) return code;
                if((detect() & item)!=0) return -1;
            }
            return detect()==Missing.None ? 0 : -1;
        }

        // Stream to a newly created file. Bound both fixed and chunked responses.
        internal static void Copy(Stream input,Stream output,long size,int limit,CancellationToken cancel,Action<long> progress) {
            if(size==0 || size < -1 || size>limit) throw new InvalidDataException();
            var buffer=new byte[65536];
            long total=0;
            for(;;) {
                cancel.ThrowIfCancellationRequested();
                int read=input.Read(buffer,0,buffer.Length);
                if(read==0) break;
                total+=read;
                if(total>limit || (size>=0 && total>size)) throw new InvalidDataException();
                output.Write(buffer,0,read);
                progress(total);
            }
            if(total==0 || (size>=0 && total!=size)) throw new InvalidDataException();
        }
        static void Fetch(Missing item,Stream file,CancellationToken token,Action<string> report) {
            var req=(HttpWebRequest)WebRequest.Create(item==Missing.Framework?NetUrl:WgUrl);
            req.AllowAutoRedirect=false;
            req.UseDefaultCredentials=false;
            req.Timeout=30000;
            req.ReadWriteTimeout=30000;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                using(timeout.Token.Register(req.Abort))
                using(var response=(HttpWebResponse)req.GetResponse()) {
                    if(response.StatusCode!=HttpStatusCode.OK || response.ResponseUri!=req.RequestUri)
                        throw new InvalidDataException();
                    long last=0;
                    using(var input=response.GetResponseStream())
                        Copy(input,file,response.ContentLength,(item==Missing.Framework?160:32)*1024*1024,
                             timeout.Token,n=>{
                                 if(n-last<1048576) return;
                                 last=n;
                                 report(Lang.T("WebDownload")+" "+Name(item)+" · "+(n/1048576)+" MiB");
                             });
                }
            }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileInfoNative {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr Handle,Subject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData {
            public uint Size;
            public IntPtr Policy,Sip;
            public uint UI,Revocation,Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State,Url;
            public uint Flags,Context;
            public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll",ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);

        static bool Trusted(string path) {
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var file=new FileInfoNative { Size=(uint)Marshal.SizeOf(typeof(FileInfoNative)), Path=path };
            var data=new TrustData {
                Size=(uint)Marshal.SizeOf(typeof(TrustData)), UI=2, Choice=1,
                Flags=0x80, // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
                File=Marshal.AllocHGlobal((int)file.Size)
            };
            try {
                Marshal.StructureToPtr(file,data.File,false);
                try { return WinVerifyTrust(new IntPtr(-1),ref action,ref data)==0; }
                finally { Marshal.DestroyStructure(data.File,typeof(FileInfoNative)); }
            } finally { Marshal.FreeHGlobal(data.File); }
        }
        internal static bool Accepted(Missing item,bool valid,string signer,string sha) {
            if(!valid) return false;
            if(item==Missing.WireGuard) return sha==WgHash;
            return item==Missing.Framework && signer=="Microsoft Corporation";
        }
        static bool Verify(Missing item,string path,Stream file) {
            if(!Trusted(path)) return false;
            if(item==Missing.WireGuard) return Accepted(item,true,null,Setup.Hash(file));
            using(var certificate=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                return Accepted(item,true,certificate.GetNameInfo(X509NameType.SimpleName,false),null);
        }
        internal static ProcessStartInfo Command(Missing item,string file,string system) {
            if(file.IndexOf('"')>=0 || !Path.IsPathRooted(file) || !Path.IsPathRooted(system))
                throw new InvalidDataException();
            if(item==Missing.Framework)
                return new ProcessStartInfo(file,"/norestart") {
                    WorkingDirectory=system, UseShellExecute=true, Verb="runas"
                };
            if(item!=Missing.WireGuard) throw new InvalidDataException();
            return new ProcessStartInfo(Path.Combine(system,"msiexec.exe"),
                "/i \""+file+"\" /passive /norestart DO_NOT_LAUNCH=1") {
                    WorkingDirectory=system, UseShellExecute=false
                };
        }
        static int Launch(Missing item,string file) {
            var spec=Command(item,file,Environment.SystemDirectory);
            using(var child=Process.Start(spec)) {
                if(child==null) return -2;
                child.WaitForExit();
                return child.ExitCode;
            }
        }

        // Keep a read lock on the authenticated bytes until the vendor installer exits.
        internal static int Stage(string root,Missing item,Action<Stream> fetch,Func<string,Stream,bool> verify,
                                  Func<string,int> launch,CancellationToken token) {
            string dir=Path.Combine(root,"Wavernix-"+Guid.NewGuid().ToString("N"));
            string file=Path.Combine(dir,item==Missing.Framework?"ndp48.exe":"wireguard.msi");
            bool created=false;
            Directory.CreateDirectory(dir);
            Setup.Check(dir);
            try {
                using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created=true;
                    fetch(output);
                }
                token.ThrowIfCancellationRequested();
                Setup.Check(dir); Setup.Check(file);
                using(var hold=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(hold.Length==0 || !verify(file,hold)) return -3;
                    token.ThrowIfCancellationRequested();
                    return launch(file);
                }
            } finally {
                // Never recurse into a staging directory, even on failure.
                try { if(created) File.Delete(file); Directory.Delete(dir); }
                catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }

        static string CacheRoot() {
            string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(!Path.IsPathRooted(root) || root.StartsWith(@"\\") ||
               new DriveInfo(Path.GetPathRoot(root)).DriveType!=DriveType.Fixed) throw new IOException();
            for(var p=new DirectoryInfo(root);p!=null;p=p.Parent) Setup.Check(p.FullName);
            return root;
        }
        internal static int Ensure(Missing plan) {
            if(plan==Missing.None) {
                if(Detect()!=Missing.None) throw new IOException();
                return 0;
            }
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            ServicePointManager.CheckCertificateRevocationList=true;
            string component;
            int code=Progress(plan,Detect,CacheRoot,Fetch,Verify,Launch,out component);
            if(code!=0 && code!=2) {
                string key=code==3010?"WebRestart":code==-3?"WebInvalid":code==-4?"WebNetwork":"WebFailure";
                MessageBox.Show(component+" · "+code+"\n\n"+Lang.T(key),Lang.T("Installer"),
                                MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            return code;
        }
        internal static int Progress(Missing plan,Func<Missing> detect,Func<string> cache,
                Action<Missing,Stream,CancellationToken,Action<string>> fetch,
                Func<Missing,string,Stream,bool> verify,Func<Missing,string,int> launch,out string last) {
            var text=new TextBlock { TextWrapping=TextWrapping.Wrap,FontSize=15,MinHeight=46 };
            var bar=new ProgressBar { Height=5,IsIndeterminate=true };
            var stop=new Button { Content=Lang.T("WebCancel"),MinWidth=110,Height=30,
                Margin=new Thickness(0,20,0,0),HorizontalAlignment=HorizontalAlignment.Right };
            var body=new StackPanel { Margin=new Thickness(22) };
            body.Children.Add(text); body.Children.Add(bar); body.Children.Add(stop);
            var dialog=new Window { Title=Lang.T("Installer")+" · 1.1.0",Width=440,Content=body,
                SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                ResizeMode=ResizeMode.NoResize };
#if !SETUP
            dialog.ShowInTaskbar=false; dialog.ShowActivated=false; dialog.Opacity=0;
#endif
            int code=-2;
            string component="";
            bool done=false;
            using(var cancel=new CancellationTokenSource()) {
                Action abort=()=>{ if(stop.IsEnabled) { stop.IsEnabled=false; cancel.Cancel(); } };
                stop.Click+=(s,e)=>abort();
                dialog.Closing+=(s,e)=>{ if(!done) {e.Cancel=true;abort();} };
                Action<string> report=message=>dialog.Dispatcher.Invoke(new Action(()=>text.Text=message));
                dialog.Loaded+=async (sender,ev)=>{
                    try {
                        code=await Task.Run(()=>Run(plan,detect,item=>{
                            component=Name(item);
                            cancel.Token.ThrowIfCancellationRequested();
                            report(Lang.T("WebDownload")+" "+component);
                            return Stage(cache(),item,output=>fetch(item,output,cancel.Token,report),
                                (path,stream)=>{
                                    report(Lang.T("WebVerify")+" "+component);
                                    return verify(item,path,stream);
                                },path=>{
                                    dialog.Dispatcher.Invoke(new Action(()=>stop.IsEnabled=false));
                                    cancel.Token.ThrowIfCancellationRequested();
                                    report(Lang.T("WebInstall")+" "+component);
                                    try { return launch(item,path); }
                                    finally { dialog.Dispatcher.Invoke(new Action(()=>stop.IsEnabled=true)); }
                                },cancel.Token);
                        }));
                    } catch(Win32Exception ex) { code=ex.NativeErrorCode==1223 ? 2 : -2; }
                    catch(WebException) {code=-4;}
                    catch(InvalidDataException) {code=-3;}
                    catch(Exception) {code=-2;}
                    finally {
                        if(cancel.IsCancellationRequested && code!=3010) code=2;
                        done=true; dialog.Close();
                    }
                };
                dialog.ShowDialog();
            }
            last=component;
            return code;
        }
    }
}
