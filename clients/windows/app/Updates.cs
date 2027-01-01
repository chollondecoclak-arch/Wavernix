using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;

using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Wavernix {
    [DataContract] internal sealed class Release {
        [DataMember(IsRequired=true)] public string tag_name {get;set;}
        [DataMember(IsRequired=true)] public bool draft {get;set;}
        [DataMember(IsRequired=true)] public bool prerelease {get;set;}
        [DataMember] public string body {get;set;}
        [DataMember(IsRequired=true)] public Asset[] assets {get;set;}
    }
    [DataContract] internal sealed class Asset {
        [DataMember(IsRequired=true)] public string name {get;set;}
        [DataMember(IsRequired=true)] public string browser_download_url {get;set;}
        [DataMember(IsRequired=true)] public long size {get;set;}
        [DataMember] public string digest {get;set;}
    }
    internal static class Releases {
        // Release engineering must pin BOTH values in reviewed source before distribution.
        internal static readonly string Repository="";
        static readonly string PublicModulus="";
        internal const string Current="1.1.0";
        internal const int Limit=48*1024*1024;
        internal static bool Configured {
            get {
                if(!Regex.IsMatch(Repository,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\z")) return false;
                try { int size=Convert.FromBase64String(PublicModulus).Length; return size==384 || size==512; }
                catch { return false; }
            }
        }
        // Only stable SemVer is eligible. Ignore build metadata in precedence.
        static string[] Parts(string v) {
            if(v==null || v.Length>128 || !Regex.IsMatch(v,
                @"\Av?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z")) return null;
            return v.TrimStart('v').Split('+')[0].Split('.');
        }
        internal static bool Newer(string tag,string current) {
            var a=Parts(tag); var b=Parts(current);
            if(a==null || b==null) return false;
            for(int i=0;i<3;i++) {
                int d=a[i].Length.CompareTo(b[i].Length);
                if(d==0) d=String.CompareOrdinal(a[i],b[i]);
                if(d!=0) return d>0;
            }
            return false;
        }
        internal static Release Parse(byte[] data) {
            if(data==null || data.Length>524288) throw new InvalidDataException();
            var reader=new DataContractJsonSerializer(typeof(Release),new DataContractJsonSerializerSettings {MaxItemsInObjectGraph=4096});
            using(var stream=new MemoryStream(data)) {
                var item=(Release)reader.ReadObject(stream);
                if(item==null || item.draft || item.prerelease || !Newer(item.tag_name,Current)) return null;
                item.body=Regex.Replace(item.body??"", @"[\p{Cf}\x00-\x08\x0B\x0C\x0E-\x1F]","");
                return item;
            }
        }
        internal static string Name(Release r) {
            if(!Newer(r.tag_name,Current) || r.draft || r.prerelease) throw new InvalidDataException();
            return "Wavernix-"+r.tag_name.TrimStart('v')+"-Setup-x64.exe";
        }
        internal static Asset Pick(Release r,string repo,bool signature) {
            var name=Name(r)+(signature?".sig":"");
            var url="https://github.com/"+repo+"/releases/download/"+r.tag_name+"/"+name;
            var asset=r.assets.Single(a=>a.name==name);
            if(asset.browser_download_url!=url || asset.size<=0 || asset.size>(signature?512:Limit))
                throw new InvalidDataException();
            return asset;
        }
        internal static bool AllowedRedirect(Uri next) {
            return next!=null && next.IsAbsoluteUri && next.Scheme=="https" && next.IsDefaultPort &&
                next.UserInfo=="" && next.Fragment=="" &&
                (next.Host=="release-assets.githubusercontent.com" || next.Host=="objects.githubusercontent.com");
        }
        static byte[] Fetch(string url,int limit,bool asset,CancellationToken cancel) {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var uri=new Uri(url);
            for(int i=0;i<3;i++) {
                cancel.ThrowIfCancellationRequested();
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.AllowAutoRedirect=false;
                req.Proxy=null;
                req.UseDefaultCredentials=false;
                req.Timeout=12000; req.ReadWriteTimeout=12000;
                req.UserAgent="Wavernix/"+Current;
                req.Accept=asset?"application/octet-stream":"application/vnd.github+json";
                using(cancel.Register(req.Abort))
                using(var reply=(HttpWebResponse)req.GetResponse()) {
                    int status=(int)reply.StatusCode;
                    if(asset && (status==302 || status==301 || status==307 || status==308)) {
                        uri=new Uri(reply.Headers["Location"],UriKind.Absolute);
                        if(!AllowedRedirect(uri)) throw new InvalidDataException();
                        continue;
                    }
                    if(status!=200 || reply.ContentLength>limit) throw new InvalidDataException();
                    using(var input=reply.GetResponseStream())
                    using(var result=new MemoryStream()) {
                        var buffer=new byte[32768];
                        int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0) {
                            cancel.ThrowIfCancellationRequested();
                            if(result.Length+n>limit) throw new InvalidDataException();
                            result.Write(buffer,0,n);
                        }
                        return result.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
        internal static Release Check(CancellationToken token) {
            if(!Configured) throw new InvalidOperationException();
            return Parse(Fetch("https://api.github.com/repos/"+Repository+"/releases/latest",524288,false,token));
        }
        internal static string Digest(byte[] bytes) {
            using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        // Bind the checksum to the repository, exact version and platform to prevent replay.
        internal static bool Verify(Asset asset,byte[] bytes,byte[] sig,string repo,byte[] modulus) {
            if(bytes.Length!=asset.size || bytes.Length==0 || bytes.Length>Limit ||
                (modulus.Length!=384 && modulus.Length!=512) || sig.Length!=modulus.Length) return false;
            string digest=Digest(bytes);
            if(asset.digest!="sha256:"+digest) return false;
            byte[] signed=Encoding.UTF8.GetBytes("Wavernix\n"+repo+"\n"+asset.name+"\n"+digest+"\n");
            using(var key=new RSACng()) {
                key.ImportParameters(new RSAParameters{Modulus=modulus,Exponent=new byte[]{1,0,1}});
                return key.VerifyData(signed,sig,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            }
        }
        internal static byte[] Download(Release r,CancellationToken token) {
            if(!Configured) throw new InvalidOperationException();
            var exe=Pick(r,Repository,false);
            var signature=Pick(r,Repository,true);
            var sig=Fetch(signature.browser_download_url,512,true,token);
            var bytes=Fetch(exe.browser_download_url,(int)exe.size,true,token);
            if(!Verify(exe,bytes,sig,Repository,Convert.FromBase64String(PublicModulus))) throw new InvalidDataException();
            return bytes;
        }
        internal static void Launch(Release r,byte[] verified) {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string path=Path.Combine(root,"Update-"+Guid.NewGuid().ToString("N")+".exe");
            LocalFiles.CheckPath(path);
            bool started=false,created=false;
            try {
                using(var write=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created=true;
                    write.Write(verified,0,verified.Length); write.Flush(true);
                }
                using(var hold=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(hold.Length!=verified.Length) throw new InvalidDataException();
                    using(var sha=SHA256.Create()) if(!sha.ComputeHash(hold).SequenceEqual(sha.ComputeHash(verified))) throw new InvalidDataException();
                    if(FileVersionInfo.GetVersionInfo(path).ProductVersion!=r.tag_name.TrimStart('v')) throw new InvalidDataException();
                    using(var child=Process.Start(new ProcessStartInfo(path,"--update-"+Lang.Code) {
                        WorkingDirectory=root,UseShellExecute=false })) started=child!=null;
                    if(!started) throw new InvalidOperationException();
                }
            } finally { if(created && !started) File.Delete(path); }
        }
    }

    sealed partial class Desktop {
        CancellationTokenSource updating;
        bool Offer(Release r) {
            var dialog=new Window {Owner=Window,Title=Lang.T("UpdateTitle")+r.tag_name,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=460,Height=310,
                ResizeMode=ResizeMode.NoResize,Background=(System.Windows.Media.Brush)Window.Resources["Panel"]};
            var panel=new DockPanel {Margin=new Thickness(18)};
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var later=new Button {Content=Lang.T("Later"),IsCancel=true,Padding=new Thickness(14,6,14,6)};
            var go=new Button {Content=Lang.T("Upgrade"),Padding=later.Padding,Margin=new Thickness(8,0,0,0)};
            go.Click+=delegate { dialog.DialogResult=true; };
            actions.Children.Add(later); actions.Children.Add(go);
            DockPanel.SetDock(actions,Dock.Bottom); panel.Children.Add(actions);
            var ink=(System.Windows.Media.Brush)Window.Resources["Ink"];
            panel.Children.Add(new TextBlock{Text=Lang.T("UpdateInfo"),TextWrapping=TextWrapping.Wrap,Foreground=ink,Margin=new Thickness(0,0,0,10)});
            DockPanel.SetDock(panel.Children[1],Dock.Top);
            panel.Children.Add(new ScrollViewer{Content=new TextBlock{Text=String.IsNullOrWhiteSpace(r.body)?Lang.T("NoNotes"):r.body,
                TextWrapping=TextWrapping.Wrap,Foreground=ink},Margin=new Thickness(0,0,0,12)});
            dialog.Content=panel;
            return dialog.ShowDialog()==true;
        }
        bool CanUpgrade() {return !closed && !busy && !dirty && ready && (state.State==Stage.Absent || state.State==Stage.Unavailable);}
        async Task Update() {
            if(updating!=null) { manualCancel=true; updating.Cancel(); return; }
            if(!Releases.Configured) {Alert(Lang.T("NotConfigured")); return;}
            await RunUpdate(Releases.Check,Offer,Releases.Download,Alert);
        }
        bool manualCancel;
        internal async Task RunUpdate(Func<CancellationToken,Release> checkLatest,Func<Release,bool> accept,
            Func<Release,CancellationToken,byte[]> download,Action<string> inform) {
            manualCancel=false;
            using(var source=new CancellationTokenSource(20000)) {
                updating=source;
                var token=source.Token;
                Btn("Updates").Content=Lang.T("Canceled");
                try {
                    var r=await Task.Run(()=>checkLatest(token));
                    source.CancelAfter(Timeout.Infinite);
                    if(closed) return;
                    token.ThrowIfCancellationRequested();
                    if(r==null) {inform(Lang.T("AppCurrent")); return;}
                    if(!accept(r)) return;
                    if(!CanUpgrade()) {inform(Lang.T("WaitUpdate")); return;}
                    source.CancelAfter(60000);
                    var bytes=await Task.Run(()=>download(r,token));
                    if(closed) return;
                    token.ThrowIfCancellationRequested();
                    var check=await Task.Run(()=>tunnel.Inspect());
                    if(closed) return;
                    token.ThrowIfCancellationRequested();
                    if(!CanUpgrade() || check.State!=state.State || WindowsTunnel.Elevated) {inform(Lang.T("WaitUpdate"));return;}
                    if(!Releases.Configured) throw new InvalidDataException();
                    Releases.Launch(r,bytes);
                    Window.Close();
                } catch(InvalidDataException) { if(!closed) inform(Lang.T("InvalidUpdate")); }
                catch { if(!closed && !manualCancel) inform(Lang.T("UpdateFailure")); }
                finally {
                    updating=null;
                    if(!closed) Btn("Updates").SetResourceReference(ContentControl.ContentProperty,"LCheckUpdates");
                }
            }
        }
    }
}
