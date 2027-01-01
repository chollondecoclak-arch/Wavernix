#if OFFLINE_TESTS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net.NetworkInformation;
using IPAddress=System.Net.IPAddress;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Wavernix {
    sealed class TestProfiles : IProfiles {
        public readonly List<Entry> Values=new List<Entry>();
        public int ThemeId {get;set;}
        public string Language {get;set;}
        public TestProfiles(){Language="ru";}
        bool winter=true;
        public bool SettingsFail, LoadFail;
        public ManualResetEventSlim LoadPause;
        public int Loads, LoadThread, Writes;
        public bool NewYear {
            get { return winter; }
            set {
                if(SettingsFail) throw new IOException("TEST_ONLY");
                Writes++;
                winter=value;
            }
        }
        public bool Fail;
        public List<Entry> Load(out int skipped) {
            Loads++;
            LoadThread=Thread.CurrentThread.ManagedThreadId;
            if(LoadPause!=null) LoadPause.Wait(5000);
            if(LoadFail) throw new IOException("TEST_ONLY");
            skipped=0; return Values.ToList();
        }
        public Entry Get(string id) { return Values.Single(p=>p.Id==id); }
        public void Save(Entry e) {
            if (Fail) throw new IOException("TEST_ONLY");
            Values.RemoveAll(p=>p.Id==e.Id); Values.Add(e);
        }
        public void Remove(string id) { Values.RemoveAll(p=>p.Id==id); }
    }
    sealed class Simulated : ITunnel {
        public Snapshot Current=new Snapshot(Stage.Absent);
        public int Calls,Checks;
        public Result Health=Result.Recent;
        public ManualResetEventSlim CheckPause;
        public LinkCheck Diagnose() {
            Checks++;
            if(CheckPause!=null) CheckPause.Wait(5000);
            if(Throw) throw new Exception("TEST_ONLY");
            return new LinkCheck(Health);
        }
        public Result Reply=Result.Done;
        public bool Throw, Ignore, FailRead;
        public string Sent;
        public ManualResetEventSlim Pause;
        public Snapshot Inspect() {
            if (FailRead) throw new InvalidOperationException("TEST_ONLY");
            return Current;
        }
        public Result Change(string id,bool start) {
            Calls++;
            Sent=id;
            if (Pause!=null) Pause.Wait(5000);
            if (Throw) throw new InvalidOperationException("TEST_ONLY");
            if (!Ignore && (Reply==Result.Done || Reply==Result.Awaiting)) Current=new Snapshot(start ? Stage.Running : Stage.Absent,Reply==Result.Awaiting?-1:0);
            return Reply;
        }
    }
    internal static class Tests {
        static int assertions;
        static bool releaseFrames;
        static double minimumContrast=Double.MaxValue;
        static string output;
        const string Sample = @"[Interface]
PrivateKey = TEST_ONLY # hidden
Address = 192.0.2.2/32, 2001:db8::2/128
DNS = 192.0.2.1
[Peer]
PublicKey = TEST_ONLY
PresharedKey = TEST_ONLY
Endpoint = gateway.invalid:51820
AllowedIPs = 0.0.0.0/0, ::/0
PersistentKeepalive = 25";
        static void Assert(bool value,string label) {
            if (!value) throw new Exception("Test failed: "+label);
            assertions++;
        }
        static void Reject(Action call,string label) {
            bool refused=false;
            try { call(); } catch(Problem e) { refused=!e.Message.Contains("TEST_ONLY"); }
            Assert(refused,label);
        }
        // Contact sheets contain only the PNG frames returned by the shipping EXE.
        static void ReviewFrames() {
            const int width=1095,height=701,gap=14;
            var pages=new[]{"home","profile","configs","settings","standard","standard-settings","standard-profile","standard-configs"};
            var files=new HashSet<string>();
            foreach (string theme in new[]{"mint","graphite","sapphire","amethyst","ice"}) {
                var sheet=new DrawingVisual();
                using (var ctx=sheet.RenderOpen()) {
                    ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(13,20,27)),null,new Rect(0,0,width*2+gap,height*2+gap));
                    for (int n=0;n<pages.Length;n++) {
                        string file=Path.Combine(output,theme+"-"+pages[n]+".png");
                        var raw=File.ReadAllBytes(file);
                        using(var data=new MemoryStream(raw)) {
                            var frame=BitmapFrame.Create(data,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                            Assert(frame.PixelWidth==width && frame.PixelHeight==height,"release frame resolution");
                            Assert(files.Add(Convert.ToBase64String(raw)),"distinct release frame");
                            if(n<4) ctx.DrawImage(frame,new Rect((n%2)*(width+gap),(n/2)*(height+gap),width,height));
                        }
                    }
                }
                var bitmap=new RenderTargetBitmap(width*2+gap,height*2+gap,96,96,PixelFormats.Pbgra32);
                bitmap.Render(sheet);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream=File.Create(Path.Combine(output,theme+"-overview.png"))) encoder.Save(stream);
            }
        }
        static void Validate() {
            Reject(()=>Config.Parse(Sample),"reject fake keys in real parser");
            Reject(()=>Config.Parse(Sample.Replace("TEST_ONLY",new String('A',43)+"=")),"zero keys");
            foreach(string k in new[]{"Jc","Jmin","Jmax","S1","H1"})
                Reject(()=>Config.Fixture(Sample.Replace("DNS = 192.0.2.1",k+" = 4"),null),"AWG directive "+k);
            var original=Config.Fixture(Sample,null);
            Assert(!original.Visible.Contains("TEST_ONLY") && !original.Visible.Contains("Key") && !original.Visible.Contains("hidden"),"redacted editor");
            var amended=original.Edit(original.Visible.Replace(":51820",":8888"));
            Assert(amended.Endpoint=="gateway.invalid:8888","edit profile");
            Assert(Config.Utf8.GetString(amended.ForTunnel()).Split(new[]{"TEST_ONLY"},StringSplitOptions.None).Length==4,"preserve three hidden values");
            Reject(()=>original.Edit(original.Visible+"\nPublicKey = TEST_ONLY"),"reject editing hidden fields");
            foreach(string endpoint in new[]{"[2001:db8::1]:51820","192.0.2.10:1","server.invalid:65535"})
                Assert(Config.Server(endpoint),"valid endpoint");
            foreach(string bad in new[]{"","a:0","a:65536","1.2.3.400:443","[bad]:44","x..com:443","a/b:8","a:80&x","::1:80","-host:2","host\n:77","a:25\n","1:8"})
                Assert(!Config.Server(bad),"invalid endpoint");
            foreach(string bad in new[]{"PostUp", "PostDown", "PreUp", "PreDown", "Table", "PublicKey", "PrivateKey", "SaveConfig", "DNS\0"})
                Reject(()=>Config.Fixture(Sample.Replace("DNS",bad),null),"reject directive");
            foreach(string bad in new[]{"[Peer]","Unknown = 1","DNS = x","PublicKey = TEST_ONLY","AllowedIPs = ::/0"})
                Reject(()=>Config.Fixture(Sample+"\n"+bad,null),"reject injected fields");
            foreach (var bad in new[]{Sample.Replace("/32","/33"),Sample.Replace("/128","/129"),Sample.Replace("= 25","= 99999"),
                Sample.Replace("[Interface]",""),Sample.Replace("Address","DNS"),Sample.Replace("192.0.2.1","host"),
                Sample.Replace("Endpoint","Address"),Sample.Replace("= 0.0.0.0/0, ::/0","= 0.0.0.0/0,"),new String(' ',65537)})
                Reject(()=>Config.Fixture(bad,null),"reject malformed");
            Assert(Desktop.SecretInput("# PrivateKey = TEST_ONLY") && Desktop.SecretInput(new String('A',43)+"=") &&
                !Desktop.SecretInput(original.Visible),"block key-shaped clipboard input without rejecting ordinary profile");
            Assert(LinkCheck.Activity(25500000,733750,0,1).Replace(',','.').Contains("5.87") &&
                LinkCheck.Activity(25500000,733750,0,1).Replace(',','.').Contains("204.00") &&
                LinkCheck.Activity(-1,5,0,1)=="" && LinkCheck.Activity(3,5,0,60)=="","decimal Mbit and counter resets");
            Assert(original.Warnings=="","full routes and DNS");
            Assert(original.Edit(original.Visible.Replace("DNS = 192.0.2.1","DNS = 192.0.2.1, 2001:db8::1").Replace(", ::/0","")).DnsWarning!=null,"mixed DNS route warning");
            string prefix=original.Visible.Replace("0.0.0.0/0, ::/0","192.0.2.0/25");
            Assert(original.Edit(prefix).DnsWarning==null,"DNS inside /25");
            Assert(original.Edit(prefix.Replace("192.0.2.0/25","192.0.2.128/25")).DnsWarning!=null,"DNS outside /25");
            Assert(original.Edit(prefix.Replace("192.0.2.1","2001:db8::1").Replace("192.0.2.0/25","2001:db8::/64")).DnsWarning==null,"IPv6 DNS route");
            Assert(original.Edit(original.Visible.Replace("DNS = 192.0.2.1","DNS = 2001:db8::1").Replace(", ::/0","")).Warnings.Contains("DNS"),"missing DNS route family");
            Assert(Config.Fixture(Sample.Replace("PersistentKeepalive","PersistentKeepAlive"),null).Visible.Contains("PersistentKeepalive"),"normalize spelling");
            Assert(original.Edit(original.Visible.Replace(", ::/0","").Replace("DNS = 192.0.2.1","")).Warnings.Contains("DNS"),"missing DNS");
            string id = new string('a',32);
            Assert(Wire.HelperArguments(id,true)=="--start "+id,"safe id");
            Assert(Wire.HelperArguments(null,false)=="--stop","stop args");
            foreach (string bad in new[]{"","-flag","../vpn","x\\y",id+" ",id+"\n",id+"\"","a & b",id+"z"})
                Reject(()=>Wire.HelperArguments(bad,true),"reject argument injection");
            const string line="\"Test Store\\wireguard.exe\" /tunnelservice \"Test Store\\WhiteVPNLink.conf.dpapi\"";
            Assert(Wire.Matches(line,@"Test Store\wireguard.exe",@"Test Store\WhiteVPNLink.conf.dpapi"),"service match");
            foreach(string bad in new[]{line+" --extra",line.Replace("Link","Other"),line.Replace("guard","test"),line.Replace("\"",""),line+"\n"})
                Assert(!Wire.Matches(bad,@"Test Store\wireguard.exe",@"Test Store\WhiteVPNLink.conf.dpapi"),"service conflict");
            Assert(Wire.ParseHandshake("peer\t120") == 120,"handshake");
            Assert(Wire.ReplyStatus(-1,500)==Result.NoStats && Wire.ReplyStatus(0,500)==Result.NoReply &&
                Wire.ReplyStatus(320,500)==Result.Recent && Wire.ReplyStatus(319,500)==Result.Stale &&
                Wire.ReplyStatus(501,500)==Result.Clock,"distinguish no handshake, stale and unknown");
            var ip4=LinkCheck.AddressBytes(System.Net.IPAddress.Parse("203.0.113.1"));
            var ip6=LinkCheck.AddressBytes(System.Net.IPAddress.Parse("2001:db8::1"));
            Assert(ip4.Length==16 && ip4[0]==2 && ip4[4]==203 && ip4[7]==1 &&
                ip6.Length>=28 && ip6[0]==23 && ip6[8]==32 && ip6[23]==1,"route lookup addresses");
            Assert(LinkCheck.Summary(true,false,1420,new bool?[0]).Contains("не задан"),"adapter without DNS");
            Assert(LinkCheck.Summary(true,null,1420,new bool?[]{true,false}).Contains("другой интерфейс"),"wrong DNS interface");
            Assert(LinkCheck.Summary(true,true,1280,new bool?[]{null}).Contains("Не все"),"unknown DNS route");
            Assert(LinkCheck.Summary(true,true,1280,new bool?[]{true}).Contains("через VPN"),"DNS through VPN");
            foreach(string bad in new[]{"","peer -1","peer nan","peer 1\npeer 2","peer 1234567890123","peer\n1"})
                Assert(Wire.ParseHandshake(bad) == -1,"reject invalid handshake");
            foreach (var value in Enum.GetValues(typeof(Result)).Cast<Result>().Where(v=>v!=Result.Done && v!=Result.Handshake))
                Assert(!String.IsNullOrEmpty(Wire.Explain(value)),"error message");
        }
        static void StartupPacketRules() {
            var profile=Config.Fixture(Sample,null);
            var v4=IPAddress.Parse("192.0.2.2");
            var v6=IPAddress.Parse("2001:db8::2");
            int sends=0;
            Func<IPAddress,IPAddress,int,bool> send=(source,target,index)=>{
                sends++;
                Assert(index==7 && ((source.Equals(v4) && target.Equals(IPAddress.Parse("203.0.113.1"))) ||
                    (source.Equals(v6) && target.Equals(IPAddress.Parse("2001:db8::1")))),"fixed target and matching address family");
                return true;
            };
            foreach(var ip in new[]{v4,v6}) {
                Assert(StartupPacket.Attempt(profile,ip,7,()=>true,(dst,i)=>i==7,send),"eligible full route");
                Assert(!StartupPacket.Attempt(profile,ip,7,()=>false,(dst,i)=>true,send),"service replaced");
                Assert(!StartupPacket.Attempt(profile,ip,7,()=>true,(dst,i)=>false,send),"foreign interface");
                Assert(!StartupPacket.Attempt(profile,ip,7,()=>true,(dst,i)=>null,send),"unknown route");
                Assert(!StartupPacket.Attempt(profile,ip,0,()=>true,(dst,i)=>true,send),"no adapter");
            }
            var only6=profile.Edit(profile.Visible.Replace("0.0.0.0/0, ::/0","::/0"));
            Assert(!StartupPacket.Attempt(only6,v4,7,()=>true,(dst,i)=>true,send),"no default for source family");
            var halves=profile.Edit(profile.Visible.Replace("0.0.0.0/0, ::/0","0.0.0.0/1, 128.0.0.0/1"));
            Assert(halves.StartupSource(v4) && !halves.StartupSource(v6),"complementary defaults");
            foreach(string address in new[]{"127.0.0.1","169.254.0.1","0.0.0.0","224.0.0.1","203.0.113.1"}) {
                var invalid=profile.Edit(profile.Visible.Replace("192.0.2.2",address));
                Assert(!StartupPacket.Attempt(invalid,IPAddress.Parse(address),7,()=>true,(dst,i)=>true,send),"unsafe or local destination");
            }
            Assert(!StartupPacket.Attempt(profile,IPAddress.Parse("192.0.2.3"),7,()=>true,(dst,i)=>true,send) &&
                sends==2,"no packet via unconfigured source or unsafe route");
        }
        static void StartupRecovery() {
            StartupPacketRules();
            const string path=@"Test Store\WhiteVPNLink.conf.dpapi";
            var config=Config.Fixture(Sample,null);
            var entry=new Entry(new string('e',32),"Test",config);
            var split=new Entry(entry.Id,"Split",config.Edit(config.Visible.Replace("0.0.0.0/0, ::/0","192.0.2.0/24")));
            Assert(!split.Profile.DefaultRoute && config.DefaultRoute &&
                config.Edit(config.Visible.Replace("0.0.0.0/0, ::/0","::/0")).DefaultRoute &&
                config.Edit(config.Visible.Replace("0.0.0.0/0, ::/0","0.0.0.0/1, 128.0.0.0/1")).DefaultRoute,"default vs private routes");
            Stage current=Stage.Absent,after=Stage.Absent;
            uint pid=42;
            int calls=0,probes=0,elapsed=0,clean=0;
            bool cleanupError=false;
            int wakeCalls=0;
            Func<long> answer=()=>0;
            Func<Config,Func<bool>,bool> wake=(p,owns)=>{ wakeCalls++; return owns(); };
            var flow=new ServiceFlow {
                Read=()=>current, Pid=()=>pid, Other=()=>false,
                Prepare=p=>{}, Cleanup=()=>{ if(cleanupError) throw new IOException(); clean++; },
                Wake=wake, Probe=()=>{ probes++; return answer(); }, Delay=ms=>elapsed+=ms,
                Run=arg=>{
                    calls++;
                    if(calls==1) {
                        Assert(arg=="/installtunnelservice \""+path+"\"","only fixed service installed");
                        current=Stage.Running;
                    } else {
                        Assert(calls==2 && arg=="/uninstalltunnelservice WhiteVPNLink","rollback own service once");
                        current=after;
                    }
                    return 0;
                }
            };
            Func<Entry,Result> start=e=>{
                current=Stage.Absent; calls=probes=elapsed=clean=wakeCalls=0;
                return flow.Apply(true,e,path);
            };
            Assert(start(entry)==Result.NoReplyStopped && elapsed==20000 && probes==11 &&
                current==Stage.Absent && calls==2 && clean==1,"verified rollback after timeout");
            Assert(wakeCalls==1,"no retry without evidence");
            Assert(Wire.ParseTraffic(config,"TEST_ONLY\t0\t0\r\n")==Traffic.Idle &&
                Wire.ParseTraffic(config,"TEST_ONLY\t0\t100")==Traffic.TxOnly &&
                Wire.ParseTraffic(config,"TEST_ONLY 1 0")==Traffic.Received &&
                Wire.ParseTraffic(config,"other 0 0")==Traffic.DifferentPeer,"single peer counters");
            foreach(string malformed in new[]{"","TEST_ONLY x 1","TEST_ONLY 0 -2","TEST_ONLY 1 1\nTEST_ONLY 1 1",
                    "TEST_ONLY 1 18446744073709551616","TEST_ONLY 0 0 0"})
                Assert(Wire.ParseTraffic(config,malformed)==Traffic.Unknown,"ignore invalid counters");
            flow.Counters=p=>Traffic.Idle;
            answer=()=>wakeCalls==2 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(entry)==Result.Handshake && calls==1 && wakeCalls==2 && elapsed==7000,"idle retry can recover");
            answer=()=>0;
            Assert(start(entry)==Result.NoTrafficStopped && calls==2 && wakeCalls==2 && elapsed==20000,
                "no endless retry on idle");
            foreach(var reading in new[]{Traffic.TxOnly,Traffic.Received,Traffic.Unknown,Traffic.DifferentPeer}) {
                flow.Counters=p=>reading;
                Assert(start(entry)==Wire.StoppedReason(true,reading) && wakeCalls==1 && calls==2,
                    "no retry for active, unknown or mismatched peer");
            }
            flow.Counters=p=>{ throw new IOException("TEST_ONLY"); };
            Assert(start(entry)==Result.NoReplyStopped && wakeCalls==1,"statistics exception does not trigger retry");
            flow.Counters=p=>{ if(probes==10) pid++; return Traffic.TxOnly; };
            Assert(start(entry)==Result.Changed && calls==1,"service replaced while reading counters");
            flow.Counters=p=>Traffic.Received;
            answer=()=>probes==11 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(entry)==Result.Handshake && calls==1,"handshake during final counters wins");
            flow.Counters=null;
            var idle=new Entry(entry.Id,"Idle",config.Edit(config.Visible.Replace("PersistentKeepalive = 25","")));
            string original=idle.Profile.Visible;
            // The simulated peer stays silent until a packet reaches the selected adapter.
            flow.Wake=(p,owns)=>StartupPacket.Attempt(p,IPAddress.Parse("192.0.2.2"),7,owns,
                (dst,index)=>index==7,(src,dst,index)=>{ wakeCalls++; return true; });
            answer=()=>wakeCalls>0 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(idle)==Result.Handshake && calls==1 && elapsed==900 && wakeCalls==1 &&
                idle.Profile.Visible==original,"idle tunnel succeeds only after queued packet without profile edits");
            answer=()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert(start(entry)==Result.Handshake && calls==1 && wakeCalls==0,"no wake after reply");
            answer=()=>wakeCalls>=3 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            flow.Wake=(p,owns)=>++wakeCalls>=3 && owns();
            Assert(start(entry)==Result.Handshake && wakeCalls==3 && calls==1,"wait for adapter");
            answer=()=>0;
            flow.Wake=(p,owns)=>{ wakeCalls++; throw new IOException("TEST_ONLY"); };
            Assert(start(entry)==Result.StartupPacketSkipped && calls==2 && wakeCalls==7 && clean==1,
                "no unbound fallback after socket errors");
            flow.Wake=(p,owns)=>false;
            answer=()=>probes==4 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(entry)==Result.Handshake && calls==1,"natural handshake without starter");
            answer=()=>0;
            flow.Wake=(p,owns)=>{
                pid++;
                return StartupPacket.Attempt(p,IPAddress.Parse("192.0.2.2"),7,owns,
                    (dst,index)=>true,(src,dst,index)=>{ wakeCalls++; return true; });
            };
            Assert(start(entry)==Result.Changed && calls==1 && wakeCalls==0,"no wake or rollback on PID race");
            flow.Wake=wake;
            Assert(start(split)==Result.Awaiting && calls==1 && clean==0 && wakeCalls==0,"never undo idle split tunnel");
            pid=0;
            Assert(start(entry)==Result.Awaiting && calls==1 && wakeCalls==0,"cannot identify service");
            pid=42;
            answer=()=>-1;
            Assert(start(entry)==Result.NoStats && calls==1 && wakeCalls==0,"stats denied");
            answer=()=>probes==11 ? -1 : 0;
            Assert(start(entry)==Result.NoStats && calls==1,"final probe unavailable");
            answer=()=>probes==11 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(entry)==Result.Handshake && calls==1 && elapsed==20000,"last instant reply");
            answer=()=>probes==6 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0;
            Assert(start(entry)==Result.Handshake && calls==1 && elapsed==7000,"delayed reply");
            answer=()=>{ pid++; return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); };
            Assert(start(entry)==Result.Changed && calls==1,"reply from replaced service not accepted");
            answer=()=>{ if(probes==11) pid++; return 0; };
            Assert(start(entry)==Result.Changed && calls==1,"replaced PID never stopped");
            answer=()=>{ if(probes==4) current=Stage.Conflict; return 0; };
            Assert(start(entry)==Result.Conflict && calls==1,"replaced command never stopped");
            answer=()=>0;
            after=Stage.AdapterActive;
            Assert(start(entry)==Result.RollbackFailed && clean==0,"adapter still active");
            after=Stage.Running;
            Assert(start(entry)==Result.RollbackFailed && clean==0,"stop failed");
            after=Stage.Absent; cleanupError=true;
            Assert(start(entry)==Result.RollbackCleanup && calls==2,"surviving copy reported");
        }
        static void UpdateTests() {
            foreach(var bad in new[]{"1.1.0","1.1.0+build","1.0.99","v1.2.0-rc.1","v02.1.1","1.1","1.1.2.exe","2.1.1+","v1.1.2\n"})
                Assert(!Releases.Newer(bad,"1.1.0"),"ignore unstable, older and invalid tags");
            Assert(Releases.Newer("v1.10.0+win","1.9.9") && Releases.Newer("2.0.0","1.99.999"),"numeric SemVer");
            Assert(!Releases.AllowedRedirect(new Uri("http://release-assets.githubusercontent.com/")) &&
                !Releases.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com.example.invalid/")) &&
                !Releases.AllowedRedirect(new Uri("https://user@objects.githubusercontent.com/")) &&
                Releases.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/file")),"strict redirect");
            string json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v1.2.0\",\"body\":\"test\",\"assets\":[]}";
            var release=Releases.Parse(Config.Utf8.GetBytes(json));
            Assert(release.body=="test" && Releases.Parse(Config.Utf8.GetBytes(json.Replace("false","true")))==null,"published stable only");
            string name=Releases.Name(release);
            var asset=new Asset{name=name,browser_download_url="https://github.com/test/demo/releases/download/v1.2.0/"+name,
                size=3,digest="sha256:"+Releases.Digest(new byte[]{1,2,3})};
            release.assets=new[]{asset};
            Assert(Releases.Pick(release,"test/demo",false)==asset,"matching release");
            bool rejected=false;
            try {Releases.Pick(release,"test/other",false);} catch(InvalidDataException){rejected=true;}
            Assert(rejected,"foreign repository");
            Assert(!Releases.Verify(asset,new byte[]{1,0,3},new byte[384],"test/demo",new byte[384]) &&
                !Releases.Verify(asset,new byte[]{1,2,3},new byte[0],"test/demo",new byte[384]),"bad digest or missing signature");
            bool valid=false;
            try { valid=Releases.Verify(asset,new byte[]{1,2,3},new byte[384],"test/demo",Enumerable.Repeat((byte)255,384).ToArray()); }
            catch(System.Security.Cryptography.CryptographicException) {}
            Assert(!valid,"invalid RSA signature blocked");
            string setup=Path.Combine(output,"Wavernix-1.1.0-Setup-x64.exe");
            var embedded=Assembly.Load(File.ReadAllBytes(setup));
            string root=Path.Combine(output,"test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string target=Path.Combine(root,"Wavernix.exe");
            string backup=Path.Combine(root,"Wavernix.previous.exe");
            string marker=Path.Combine(root,"settings.fixture");
            var prior=Path.Combine(output,"prior-build.fixture");
            string current=Path.Combine(output,"Wavernix.exe");
            try {
                File.WriteAllText(marker,"TEST_ONLY");
                File.Copy(File.Exists(prior)?prior:current,target);
                var old=Releases.Digest(File.ReadAllBytes(target));
                string hash;
                using(var reader=new StreamReader(embedded.GetManifestResourceStream("Digest"))) hash=reader.ReadToEnd().Trim();
                bool blocked=false;
                try { using(var broken=new MemoryStream(new byte[5])) Setup.Replace(root,broken,hash); }
                catch(InvalidDataException){blocked=true;}
                Assert(blocked && Releases.Digest(File.ReadAllBytes(target))==old && !File.Exists(backup),"failed update preserves previous EXE");
                using(var payload=embedded.GetManifestResourceStream("Payload")) Setup.Replace(root,payload,hash);
                Assert(File.ReadAllBytes(target).SequenceEqual(File.ReadAllBytes(current)) && old==Releases.Digest(File.ReadAllBytes(backup)) &&
                    File.ReadAllText(marker)=="TEST_ONLY" && !Directory.GetFiles(root,"*.tmp").Any(),"update with backup and unchanged data");
                Console.WriteLine("Setup payload and replacement verified, previous binary distinct: "+(old!=Releases.Digest(File.ReadAllBytes(target))));
            } finally {
                foreach(string file in new[]{marker,backup,target}) if(File.Exists(file)) File.Delete(file);
                Directory.Delete(root);
            }
        }
        static void ValidateFlow() {
            Assert(WindowsTunnel.IsActive(OperationalStatus.Unknown,false)==false,"unbound adapter without IP");
            Assert(WindowsTunnel.IsActive(OperationalStatus.Up,true)==true,"up adapter");
            Assert(WindowsTunnel.Reconcile(Stage.Absent,()=>WindowsTunnel.IsActive(OperationalStatus.Unknown,true))==
                Stage.Unknown,"uncertain adapter with IP cannot prove disconnect");
            foreach (var inactive in new[]{Stage.Absent,Stage.Stopped,Stage.Unavailable}) {
                Assert(WindowsTunnel.Reconcile(inactive,()=>true)==Stage.AdapterActive,"live adapter prevents false off");
                Assert(WindowsTunnel.Reconcile(inactive,()=>false)==inactive,"confirmed inactive adapter");
                Assert(WindowsTunnel.Reconcile(inactive,()=>{throw new IOException();})==Stage.Unknown,"uncertain adapter");
            }
            const string path=@"Test Store\WhiteVPNLink.conf.dpapi";
            var profile=new Entry(new string('f',32),"Test",Config.Fixture(Sample,null));
            Stage current=Stage.Absent;
            bool other=false,failWrite=false,failClean=false,race=false;
            int calls=0,cleaned=0,exit=0,wait=0;
            string arguments="";
            long reply=0;
            Stage after=Stage.Running;
            var flow=new ServiceFlow {
                Read=()=>current,Other=()=>other,
                Prepare=p=>{ if(failWrite) throw new IOException(); if(race) current=Stage.Conflict; },
                Cleanup=()=>{ if(failClean) throw new IOException(); cleaned++; },
                Run=a=>{ calls++; arguments=a; current=after; return exit; },
                Delay=ms=>{wait+=ms;},Probe=()=>reply
            };
            foreach (Stage s in new[]{Stage.Unknown,Stage.AdapterActive,Stage.Conflict,Stage.Unavailable,Stage.Starting,Stage.Stopping}) {
                current=s;
                Assert(flow.Apply(true,profile,path)!=Result.Done && flow.Apply(false,null,path)!=Result.Done && calls==0,"reject unsafe service state");
            }
            current=Stage.Absent; other=true;
            Assert(flow.Apply(true,profile,path)==Result.Busy && calls==0,"other tunnel");
            other=false; failWrite=true;
            Assert(flow.Apply(true,profile,path)==Result.Storage && calls==0,"no command if encryption failed");
            failWrite=false; race=true;
            Assert(flow.Apply(true,profile,path)==Result.Changed && calls==0,"service race");
            current=Stage.Absent; race=false;
            Assert(flow.Apply(true,profile,path)==Result.Awaiting && wait==2700 && arguments=="/installtunnelservice \""+path+"\"","exact service create and no handshake");
            after=Stage.Absent;
            Assert(flow.Apply(false,null,path)==Result.Done && cleaned==1 && arguments=="/uninstalltunnelservice WhiteVPNLink","stop and clean");
            after=Stage.Running; reply=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert(flow.Apply(true,profile,path)==Result.Handshake,"real timestamp required");
            after=Stage.Stopping; wait=0;
            Assert(flow.Apply(false,null,path)==Result.TimedOut && wait==15000 && cleaned==1,"do not clean live config");
            current=Stage.Running; after=Stage.AdapterActive; wait=0;
            Assert(flow.Apply(false,null,path)==Result.TimedOut && wait==15000 && cleaned==1,"do not confirm stop with live adapter");
            current=Stage.Stopped; after=Stage.Absent; failClean=true;
            Assert(flow.Apply(false,null,path)==Result.Cleanup,"report cleanup failure");
            failClean=false; exit=-2;
            Assert(flow.Apply(true,profile,path)==Result.TimedOut,"process timeout");
            exit=1;
            Assert(flow.Apply(true,profile,path)==Result.Failed && cleaned==2,"failed start cleanup");
            exit=0; wait=0;
            Assert(flow.Apply(true,profile,path)==Result.NoService && wait==15000 && cleaned==3,"exit zero without service");
            after=Stage.Starting;
            Assert(flow.Apply(true,profile,path)==Result.Pending && cleaned==3,"do not clean pending service");
            int attempts=0;
            after=Stage.Running; current=Stage.Absent;
            flow.Probe=()=> ++attempts==1 ? -1 : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert(flow.Apply(true,profile,path)==Result.Handshake && attempts==2,"adapter ready after service");
            current=Stage.Absent;
            flow.Probe=()=>{ current=Stage.Stopped; return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); };
            Assert(flow.Apply(true,profile,path)==Result.NoService,"service died while reading handshake");
        }

        static void Click(Desktop ui,string id) {
            var button=ui.Get<Button>(id);
            Assert(button.IsEnabled,"enabled "+id);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Page(Desktop ui,string id) { ui.Get<RadioButton>(id).IsChecked=true; }
        static string Text(Desktop ui,string id) { return ui.Get<TextBlock>(id).Text; }
        static double Linear(byte b) {
            double s=b/255.0;
            return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);
        }
        static double Luminance(Brush brush) {
            var c=((SolidColorBrush)brush).Color;
            return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
        }
        static double Contrast(Brush a,Brush b) {
            double x=Luminance(a),y=Luminance(b);
            double ratio=(Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
            minimumContrast=Math.Min(minimumContrast,ratio);
            return ratio;
        }
        static void CheckSkin(Desktop ui,Skin skin) {
            Assert(ui.Window.Icon==skin.Logo(ui.Get<ToggleButton>("WinterSwitch").IsChecked==true) && ui.Get<Image>("Mark").Source==ui.Window.Icon &&
                ui.Get<System.Windows.Documents.Run>("BrandAccent").Foreground==skin.Accent,"same icon and accent "+skin.Title);
            foreach (var role in new[]{"Ink","Muted","Blue"}) foreach (var bg in new[]{"Panel","Page"}) {
                double ratio=Contrast((Brush)ui.Window.Resources[role],(Brush)ui.Window.Resources[bg]);
                Assert(ratio>=4.5,skin.Title+" "+role+"/"+bg+" contrast "+ratio);
            }
            Assert(Contrast(skin.Preview,skin.PreviewText)>=4.5,"preview contrast");
            Assert(Contrast((Brush)ui.Window.Resources["Ink"],(Brush)ui.Window.Resources["Line"])>=4.5,"disabled labels");
            Assert(Contrast((Brush)ui.Window.Resources["Muted"],(Brush)ui.Window.Resources["Tint"])>=4.5,"selected profile labels "+skin.Title);
            Assert(Contrast(skin.Accent,(Brush)ui.Window.Resources["Contrast"])>=4.5,"button contrast "+skin.Title);
            Assert(Contrast(skin.Accent,(Brush)ui.Window.Resources["Tint"])>=4.5,"navigation contrast "+skin.Title);
            Assert(Luminance(skin.Accent)<.60,"accent brightness");
            foreach (var tile in Skin.All)
                Assert(ui.Get<Button>(tile.Control).Tag==tile.Logo(ui.Get<ToggleButton>("WinterSwitch").IsChecked==true),"preview logo "+tile.Title);
        }
        static bool Visible(FrameworkElement element,FrameworkElement root) {
            for (DependencyObject a=element;a!=null;a=VisualTreeHelper.GetParent(a)) {
                if(a==root) return true;
                if(a is UIElement && ((UIElement)a).Visibility!=Visibility.Visible) return false;
            }
            return false;
        }
        static Rect Bounds(FrameworkElement c,FrameworkElement root) {
            return new Rect(c.TranslatePoint(new Point(),root),
                c.TranslatePoint(new Point(c.ActualWidth,c.ActualHeight),root));
        }
        static void Layout(Desktop ui,FrameworkElement visual,int width,int height,string name) {
            var viewport=ui.Get<Grid>("Viewport");
            var content=Bounds(viewport,visual);
            var sidebar=Bounds(ui.Get<Border>("Sidebar"),visual);
            Assert(Math.Abs(content.Right-width)<=2 && Math.Abs(content.Bottom-height)<=2 &&
                Math.Abs(content.Left-sidebar.Right)<2 && Math.Abs(sidebar.Bottom-height)<2,"two columns "+name);
            Assert(ui.Get<UniformGrid>("Navigation").Columns==1 && ui.Get<UniformGrid>("Navigation").Rows==4,"vertical navigation");
            Assert(new[]{"Home","Profile","Edit","Settings"}.Count(p=>Visible(ui.Get<Grid>(p),visual))==1,"one page "+name);
            var bg=ui.Get<Border>("GlobeArea").Background as ImageBrush;
            var small=ui.Get<Image>("SmallWorld");
            var toggle=ui.Get<ToggleButton>("WinterSwitch");
            var art=ui.Get<Grid>("HolidayLayer");
            bool home=Visible(ui.Get<Grid>("Home"),visual);
            bool winter=home && toggle.IsChecked==true;
            bool accents=!home && toggle.IsChecked==true;
            var snow=ui.Get<Grid>("Snow");
            var lines=ui.Get<Border>("Links");
            bool profile=Visible(ui.Get<Grid>("Profile"),visual);
            Assert(Visible(lines,visual)==profile && (lines.Background!=null)==profile &&
                viewport.ClipToBounds && !lines.IsHitTestVisible && lines.ClipToBounds,"profile lines "+name);
            Assert(Visible(snow,visual)==(toggle.IsChecked==true) && snow.Children.Count==(toggle.IsChecked==true?3:0)
                && !snow.IsHitTestVisible && snow.ClipToBounds,"snow layers "+name);
            var homeTree=ui.Get<Viewbox>("HomeTree");
            Assert(Visible(homeTree,visual)==winter,"extra tree "+name);
            if(winter) {
                var scene=homeTree.Child as Canvas;
                Assert(homeTree.Width==48 && homeTree.Height==44 && scene!=null && !scene.ClipToBounds &&
                    !homeTree.IsHitTestVisible && homeTree.Stretch==Stretch.Uniform,"uncropped compact tree "+name);
                var ink=VisualTreeHelper.GetDescendantBounds(scene);
                Assert(ink.Width>42 && ink.Height>39 && ink.Left>=0 && ink.Top>=0 && ink.Right<=48 && ink.Bottom<=44,
                    "full tree artwork "+ink+" "+name);
            }
            var trees=ui.Get<Viewbox>("WinterPines");
            Assert(Visible(trees,visual)==accents && !trees.IsHitTestVisible && !trees.Focusable &&
                trees.Stretch==Stretch.Uniform,"sidebar winter scenery "+name);
            int visibleAccents=0;
            foreach(string id in new[]{"ProfileSnow","LibrarySnow","DraftSnow","SettingsSnow"}) {
                var accent=ui.Get<Control>(id);
                Assert(!accent.IsHitTestVisible && !accent.Focusable && !accent.IsTabStop,"passive snow "+id);
                if(Visible(accent,visual)) visibleAccents++;
            }
            Assert(visibleAccents==(accents?1:0),"seasonal heading "+name);
            Assert(Visible(art,visual)==winter && !art.IsHitTestVisible,"passive decorations on home only "+name);
            foreach(string part in new[]{"Snowfall","WinterLeft","WinterRight"}) {
                var image=ui.Get<Image>(part);
                Assert((image.Source!=null)==winter && image.Stretch==Stretch.Uniform,"decorations detach "+name);
                if(!winter || part=="Snowfall") continue;
                var box=Bounds(image,visual);
                Assert(box.Width>30 && box.Height>30 && box.Bottom<=Bounds(ui.Get<Border>("ProfileCard"),visual).Top+1,
                    "winter art placement "+name);
                foreach(string id in new[]{"StateTitle","StateDetail","Power"}) {
                    var control=Bounds(ui.Get<FrameworkElement>(id),visual);
                    var intersection=Rect.Intersect(box,control);
                    Assert(intersection.IsEmpty || intersection.Width<2 || intersection.Height<2,
                        "unobscured "+id+" in "+name);
                }
            }
            if(Visible(ui.Get<Grid>("Home"),visual)) {
                var card=Bounds(ui.Get<Border>("ProfileCard"),visual);
                Assert(Math.Abs(card.Left+card.Right-content.Left-content.Right)<4,"centred card "+name);
                Assert(bg!=null && bg.Stretch==Stretch.UniformToFill && bg.ImageSource.Width==bg.ImageSource.Height,"globe cover "+name);
                var action=ui.Get<Button>("Action");
                var label=ui.Get<TextBlock>("PowerLabel");
                var background=action.IsEnabled ? action.Background : (Brush)ui.Window.Resources["Line"];
                Assert(Contrast(label.Foreground,background)>=4.5,"actual action label contrast "+name);
                var power=Bounds(ui.Get<Button>("Power"),visual);
                Assert(power.Width>50 && Math.Abs(power.Width-power.Height)<2,"round power "+name+" "+power);
            } else Assert(bg==null,"no background on other pages "+name);
            if(Visible(ui.Get<Grid>("Profile"),visual)) {
                var world=Bounds(small,visual);
                Assert(small.Source!=null && small.Stretch==Stretch.Uniform && world.Width<content.Width*.42 &&
                    Math.Abs(world.Width-world.Height)<2,"small globe "+name);
            } else Assert(small.Source==null,"no profile globe on other pages "+name);
            if(Visible(ui.Get<Grid>("Settings"),visual)) {
                Assert(Visible(toggle,visual) && System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(toggle) &&
                    toggle.IsEnabled && toggle.Focusable && toggle.ActualWidth>=130,"usable winter switch "+name);
                var choices=ui.Get<UniformGrid>("ThemeChoices");
                Assert(choices.Columns==5 && choices.Children.Count==5 &&
                    choices.Children.Cast<Button>().Select(t=>t.Name).SequenceEqual(new[]{"Dark","Ocean","Iris","Light","Ice"}),"five visible themes");
                var guide=Bounds(ui.Get<Border>("About"),visual);
                var first=Bounds(ui.Get<TextBlock>("Step1"),visual);
                var last=Bounds(ui.Get<TextBlock>("Privacy"),visual);
                Assert(first.Top-guide.Top>15 && last.Bottom<=guide.Bottom-2,"instructions fit "+name+" "+last+" in "+guide);
                if(Lang.Code=="en") Assert(Text(ui,"Step1").Contains("separate app") &&
                    Text(ui,"Step2").Contains("Import .conf") && Text(ui,"Step4").Contains("Disconnect") &&
                    Text(ui,"Privacy").Contains("running"),"English instructions");
                else Assert(Text(ui,"Step1").Contains("WireGuard (WG) для Windows") &&
                    Text(ui,"Step1").Contains("AmneziaWG (AWG) поддерживается в отдельном клиенте") &&
                    Text(ui,"Step2").Contains("Импортировать .conf") && Text(ui,"Step4").Contains("Сервер ответил") &&
                    Text(ui,"Privacy").Contains("не отключает VPN"),"truthful instructions");
            }
            var areas=new Dictionary<string,Rect>();
            foreach (var id in new[]{"Mark","Brand","HomeTab","ProfileTab","EditorTab","SettingsTab","ProductLabel","AppVersion",
                "Minimize","Maximize","Exit","StateTitle","StateDetail","HomeTree","PowerScale","Message","Refresh","Diagnose","Action","ImportHome",
                "ProfileLabel","EmptyText","Profiles","Endpoint","ProfileTitle","ProfileHint","SmallWorld","Details","Choose","ProfileEdit",
                "NoDraft","Create","ImportEdit","EditTitle","Editor","Label","Guide","Keepalive","EditDns","SmallMtu","KeyClient","KeyHost","KeyPair","Feedback","Check","Save","Remove","Discard",
                "WinterPines","ProfileSnow","LibrarySnow","DraftSnow","SettingsSnow",
                "ProfileHeading","LibraryHeading","ThemeHeading","LanguageHeading","Russian","English","Updates","ThemeNote","WinterSwitch","Dark","Light","Ice","Ocean","Iris","Step1","Step2","Step3","Step4","Privacy"}) {
                var c=ui.Get<FrameworkElement>(id);
                if(!Visible(c,visual)) continue;
                var rect=Bounds(c,visual);
                Assert(rect.Left>=-1 && rect.Top>=-1 && rect.Right<=width+2 && rect.Bottom<=height+2,"bounds "+id+" in "+name+" "+rect);
                if(rect.Height<1 && c is TextBlock && String.IsNullOrEmpty(((TextBlock)c).Text)) continue;
                Assert(rect.Width>0 && rect.Height>0,"visible "+id+" "+name);
                foreach(var pair in areas) {
                    var overlap=Rect.Intersect(pair.Value,rect);
                    if(overlap.Width>1 && overlap.Height>1) throw new Exception(name+" overlap "+id+" and "+pair.Key+" "+overlap);
                }
                areas.Add(id,rect);
                if(c is RadioButton) {
                    var label=(StackPanel)((RadioButton)c).Content;
                    var labelBox=Bounds(label,visual);
                    Assert(labelBox.Right<=rect.Right+1 && labelBox.Left>=rect.Left &&
                        label.Children.Count==2 && label.DesiredSize.Width<=label.ActualWidth+1,"full nav label "+id+" "+name);
                }
            }
        }
        static void Render(Desktop ui,string name,int width=1006,int height=672) {
            var visual=(FrameworkElement)ui.Window.Content;
            visual.Width=width; visual.Height=height;
            visual.Measure(new Size(width,height));
            visual.Arrange(new Rect(0,0,width,height));
            visual.UpdateLayout();
            Assert(visual.ActualWidth==width && visual.ActualHeight==height,"content bounds "+name);
            Layout(ui,visual,width,height,name);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var corner=new byte[4];
            bitmap.CopyPixels(new Int32Rect(width-2,height-2,1,1),corner,4,0);
            Assert(corner[3]==255,"no clipped background in "+name);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f=File.Create(Path.Combine(output,name+".png"))) encoder.Save(f);
        }
        static async Task StartupAndPreferences() {
            var vault=new TestProfiles { ThemeId=1 };
            var tunnel=new Simulated();
            var fake=Config.Fixture(Sample,null);
            for(int i=1;i<=256;i++) vault.Values.Add(new Entry(i.ToString("x32"),"Тест "+i,fake));
            int thread=Thread.CurrentThread.ManagedThreadId;
            using (var pause=new ManualResetEventSlim(false)) {
                vault.LoadPause=pause;
                var ui=new Desktop(vault,tunnel);
                var list=ui.Get<StackPanel>("List");
                Assert(vault.Loads==0 && vault.Writes==0 && list.Children.Count==0,"no eager profile access");
                var pending=ui.Refresh();
                await ui.Refresh();
                await ui.Power();
                Assert(!pending.IsCompleted && tunnel.Calls==0 && !ui.Get<Button>("Power").IsEnabled &&
                    !ui.Get<Button>("Create").IsEnabled && !ui.Get<Button>("ImportEdit").IsEnabled,"safe pending load");
                Page(ui,"SettingsTab");
                var toggle=ui.Get<ToggleButton>("WinterSwitch");
                toggle.IsChecked=false;
                Assert(!vault.NewYear && vault.Writes==1 && vault.ThemeId==1,"independent preference");
                pause.Set();
                await pending;
                vault.LoadPause=null;
                Assert(vault.LoadThread!=thread && vault.Loads==1 && list.Children.Count==0,"single background load and lazy list");
                Assert(ui.Get<ComboBox>("Profiles").Items.Count==256,"all profiles available");
                Page(ui,"EditorTab");
                Assert(list.Children.Count==256,"full library");
                var first=list.Children[0];
                Page(ui,"HomeTab");
                await ui.Refresh();
                Page(ui,"EditorTab");
                Assert(vault.Loads==1 && first==list.Children[0],"no redundant library rebuild");
                Page(ui,"SettingsTab");
                Click(ui,"Iris");
                Assert(!vault.NewYear && vault.ThemeId==3 && vault.Writes==1,"theme changes keep preference");
                var restored=new Desktop(vault,tunnel);
                Assert(restored.Get<ToggleButton>("WinterSwitch").IsChecked==false &&
                    restored.Get<Image>("WinterLeft").Source==null && restored.Window.Icon==Skin.All[3].Mark,"restore nonseasonal theme");
                vault.SettingsFail=true;
                toggle.IsChecked=true;
                Assert(Text(ui,"ThemeHeading").Contains("Сбой") && !Text(ui,"ThemeNote").Contains("TEST_ONLY") &&
                    !vault.NewYear,"settings failure is reported without details");
                Render(ui,"settings-error",600,360);
                vault.SettingsFail=false;
                toggle.IsChecked=false;
                toggle.IsChecked=true;
                Assert(vault.NewYear && Text(ui,"ThemeHeading")=="Оформление" && tunnel.Calls==0,"settings recovery without VPN");
            }
            var failed=new Desktop(new TestProfiles{LoadFail=true},tunnel);
            await failed.Refresh();
            Assert(Text(failed,"Message").Contains("хранилищу") && !Text(failed,"Message").Contains("TEST_ONLY"),"load failure redacted");
            var status=failed.Get<TextBlock>("Message");
            failed.Get<Button>("Refresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<100 && status.Text.Contains("хранилищу");i++) await Task.Delay(10);
            Assert(!status.Text.Contains("хранилищу"),"unchanged service still clears dismissed notice");
        }
        static async Task Actions() {
            var store=new TestProfiles { ThemeId=1 };
            store.Values.Add(new Entry(new string('e',32),"Test",Config.Fixture(Sample,null)));
            var tunnel=new Simulated();
            var app=new Desktop(store,tunnel);
            await app.Refresh();
            Click(app,"Power");
            for(int i=0;i<100 && !app.Get<Button>("Action").IsEnabled;i++) await Task.Delay(10);
            Assert(tunnel.Calls==1 && Text(app,"PowerLabel")=="Отключить","one click to start");
            tunnel.Ignore=true;
            tunnel.Pause=new ManualResetEventSlim(false);
            Click(app,"Action");
            await app.Power();
            Assert(!app.Get<Button>("Power").IsEnabled && !app.Get<Button>("Action").IsEnabled,"duplicate stop blocked");
            tunnel.Pause.Set();
            for(int i=0;i<100 && !app.Get<Button>("Action").IsEnabled;i++) await Task.Delay(10);
            Assert(tunnel.Calls==2 && Text(app,"StateTitle")=="Туннель включён" &&
                Text(app,"Message").Contains("не подтверждено"),"failed stop is not disconnected");
            tunnel.Current=new Snapshot(Stage.AdapterActive);
            await app.Refresh();
            await app.Power();
            Assert(Text(app,"StateTitle")=="Адаптер активен" && tunnel.Calls==2,"no operation if residual adapter");
            tunnel.Current=new Snapshot(Stage.Running,-1);
            await app.Refresh();
            Click(app,"Exit");
            Assert(tunnel.Calls==2 && tunnel.Current.State==Stage.Running && app.effects.Fall==null,"close leaves VPN running");
            var during=new Desktop(store,tunnel);
            await during.Refresh();
            tunnel.Pause.Reset();
            tunnel.Ignore=false;
            var pending=during.Power();
            Click(during,"Exit");
            tunnel.Pause.Set();
            await pending;
            Assert(tunnel.Calls==3 && tunnel.Current.State==Stage.Absent && during.effects.Fall==null,"close during stop");
            var draft=new Desktop(store,tunnel);
            await draft.Refresh();
            draft.SetDraft("Test2",Config.Fixture(Sample,null));
            Click(draft,"Exit");
            Assert(store.Values.Count==1 && draft.effects.Fall==null,"close does not save draft");
        }
        static async Task Languages() {
            Assert(Lang.Choose(null,"ru")=="ru" && Lang.Choose(null,"fr")=="en" && Lang.Choose("en","ru")=="en","OS fallback");
            var vault=new TestProfiles();
            var tunnel=new Simulated();
            var ui=new Desktop(vault,tunnel);
            await ui.Refresh();
            Page(ui,"SettingsTab");
            int downloads=0;
            string updateOutcome=null;
            Func<Release,CancellationToken,byte[]> fakeDownload=(r,t)=>{ downloads++; throw new InvalidDataException(); };
            Func<CancellationToken,Release> found=t=>new Release{tag_name="v1.2.0"};
            await ui.RunUpdate(found,r=>false,fakeDownload,message=>updateOutcome=message);
            Assert(downloads==0 && updateOutcome==null,"declining does not download");
            await ui.RunUpdate(t=>{throw new System.Net.WebException();},r=>true,fakeDownload,message=>updateOutcome=message);
            Assert(updateOutcome==Lang.T("UpdateFailure") && downloads==0,"offline update");
            await ui.RunUpdate(found,r=>true,fakeDownload,message=>updateOutcome=message);
            Assert(updateOutcome==Lang.T("InvalidUpdate") && downloads==1,"corrupt setup blocked");
            ui.SetState(new Snapshot(Stage.Running,-1));
            await ui.RunUpdate(found,r=>true,fakeDownload,message=>updateOutcome=message);
            Assert(updateOutcome==Lang.T("WaitUpdate") && downloads==1 && tunnel.Calls==0,"active VPN preserved");
            await ui.Refresh();
            var keys=Lang.Values.Keys.ToArray();
            Click(ui,"English");
            Assert(vault.Language=="en" && keys.All(k=>!String.IsNullOrEmpty(Lang.T(k))) &&
                Lang.Values.Count==keys.Length,"resource parity");
            foreach(string page in new[]{"Settings","Home","Profile","Editor"}) {
                Page(ui,page+"Tab");
                Render(ui,"en-"+page,1095,701);
                Render(ui,"en-small-"+page,600,300);
                Render(ui,"en-mid-"+page,870,580);
            }
            ui.SetDraft("Данные",Config.Fixture(Sample,null));
            string draft=ui.Get<TextBox>("Editor").Text;
            Render(ui,"en-edit",600,300);
            Click(ui,"Russian"); Click(ui,"English");
            Assert(ui.Get<TextBox>("Label").Text=="Данные" && ui.Get<TextBox>("Editor").Text==draft,"draft untouched");
            var restored=new Desktop(vault,tunnel);
            await restored.Refresh();
            Assert(Text(restored,"AppVersion")=="Version 1.1.0","language persists");
            tunnel.Current=new Snapshot(Stage.Running,-1);
            await restored.Refresh();
            Click(restored,"Russian"); Click(restored,"English");
            Assert(Text(restored,"PowerLabel")=="Disconnect" && tunnel.Calls==0,"live switch never touches tunnel");
            foreach(Result result in Enum.GetValues(typeof(Result)))
                Assert(!System.Text.RegularExpressions.Regex.IsMatch(Wire.Explain(result)+(Wire.LastAttempt(result)??""),"[А-Яа-я]"),"English diagnosis");
            restored.InvalidateAfterResume();
            Assert(Text(restored,"StateTitle")=="Status unknown","invalidate stale status on resume");
            await restored.Refresh();
            Assert(Text(restored,"PowerLabel")=="Disconnect" && tunnel.Calls==0,"resume rechecks without reconnecting");
            Click(restored,"Russian");
            restored.Window.Close(); ui.Window.Close();
        }
        static async Task Exercise() {
            Validate();
            ValidateFlow();
            StartupRecovery();
            UpdateTests();
            await StartupAndPreferences();
            await Actions();
            var vault=new TestProfiles { ThemeId=1 };
            var tunnel=new Simulated();
            var ui=new Desktop(vault,tunnel);
            Assert(ui.Window.WindowState==WindowState.Normal && ui.Window.WindowStartupLocation==WindowStartupLocation.CenterScreen &&
                   ui.Window.Width==1095 && ui.Window.Height==701,"normal centered window");
            await ui.Refresh();
            var brand=ui.Get<TextBlock>("Brand");
            Assert(ui.Window.Title=="Wavernix" && new System.Windows.Documents.TextRange(brand.ContentStart,brand.ContentEnd).Text=="Wavernix" &&
                Text(ui,"Step1").Contains("Wavernix") && Text(ui,"ProfileHint").Contains("Wavernix"),
                "name on title, wordmark, instructions and profile");
            Assert(Text(ui,"ProductLabel")=="Wavernix VPN" && Text(ui,"AppVersion")=="Версия 1.1.0","sidebar brand and version");
            Assert(Text(ui,"PowerLabel").Contains("Импортировать"),"empty action");
            Assert(Skin.All.Length==5 && Skin.All.Select(t=>t.Id).SequenceEqual(new[]{0,1,2,3,5}),"five stable IDs");
            Assert(Skin.FromId(4).Control=="Dark" && Skin.FromId(5).Control=="Ice" &&
                Skin.FromId(255).Control=="Dark","retired palette fallback preserves Ice");
            var legacyStore=new TestProfiles { ThemeId=4 };
            var legacy=new Desktop(legacyStore,tunnel);
            CheckSkin(legacy,Skin.All[1]);
            Assert(legacyStore.ThemeId==4,"no implicit settings rewrite");
            Click(legacy,"Ice");
            Assert(legacyStore.ThemeId==5,"original Ice ID");
            legacy.Window.Close();
            var tabs=new[]{"HomeTab","ProfileTab","EditorTab","SettingsTab"};
            var shape=new byte[96*96*4];
            Skin.All[1].Mark.CopyPixels(shape,96*4,0);
            var colors=new HashSet<string>();
            for(int index=0;index<Skin.All.Length;index++) {
                var skin=Skin.All[index];
                Page(ui,"SettingsTab");
                Click(ui,skin.Control);
                Assert(vault.ThemeId==skin.Id,"saved theme id");
                CheckSkin(ui,skin);
                var pixels=new byte[shape.Length];
                skin.Mark.CopyPixels(pixels,96*4,0);
                Assert(Enumerable.Range(0,96*96).All(i=>pixels[4*i+3]==shape[4*i+3]),"logo keeps alpha mask");
                Assert(colors.Add(Convert.ToBase64String(pixels)),"different gradients");
                foreach (string tab in tabs) {
                    Page(ui,tab);
                    Render(ui,"regular-"+index+"-"+tab);
                    Render(ui,"small-"+index+"-"+tab,600,300);
                }
                var restored=new Desktop(vault,tunnel);
                CheckSkin(restored,skin);
                Assert(((ImageBrush)restored.Get<Border>("GlobeArea").Background).ImageSource==skin.Globe,"restored globe");
                var toggle=ui.Get<ToggleButton>("WinterSwitch");
                Assert(toggle.IsChecked==true && restored.Get<Image>("Snowfall").Source==skin.WinterArt(0),"restored winter");
                Assert(ui.effects.Fall!=null && ui.effects.Paused,"hidden snow suspended");
                Assert(skin.Logo(true).IsFrozen && skin.Logo(true)!=skin.Mark,"winter mark cached");
                if(index==1) {
                    var canvas=restored.Get<Grid>("Snow");
                    if(releaseFrames) {
                        restored.Window.ShowActivated=false;
                        restored.Window.ShowInTaskbar=false;
                        restored.Window.Opacity=0;
                        restored.Window.Show();
                        await Task.Delay(350);
                    } else {
                        restored.effects.SetActive(true);
                        await Task.Delay(150);
                        restored.effects.Fall.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(2),System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
                    }
                    double priorOffset=0;
                    foreach(Border layer in canvas.Children) {
                        var y=((TranslateTransform)layer.RenderTransform).Y;
                        Assert(y>priorOffset,"moving snow, different speeds "+y+" "+priorOffset+" paused="+restored.effects.Fall.IsPaused+" active="+restored.Window.IsVisible+" animated="+layer.RenderTransform.HasAnimatedProperties+" time="+restored.effects.Fall.CurrentTime+" state="+restored.effects.Fall.CurrentState);
                        priorOffset=y;
                    }
                    if(releaseFrames) restored.Window.WindowState=WindowState.Minimized;
                    else restored.effects.SetActive(false);
                    for(int i=0;i<80 && !restored.effects.Fall.IsPaused;i++) await Task.Delay(20);
                    await Task.Delay(60);
                    var transform=(TranslateTransform)canvas.Children[0].RenderTransform;
                    double pos=transform.Y;
                    await Task.Delay(130);
                    // A final subpixel adjustment can land after the interactive pause tick.
                    Assert(Math.Abs(transform.Y-pos)<.25 && restored.effects.Paused && restored.effects.Fall.IsPaused,"snow paused "+pos+" to "+transform.Y+" paused="+restored.effects.Fall.IsPaused);
                    if(releaseFrames) {
                        restored.Window.WindowState=WindowState.Normal;
                        await Task.Delay(240);
                        Assert(!restored.effects.Paused && transform.Y>pos,"resume on restore");
                        restored.Window.Close();
                    }
                }
                toggle.IsChecked=false;
                CheckSkin(ui,skin);
                Assert(ui.effects.Fall==null && ui.Window.Icon==skin.Mark,"remove snow clock and restore mark");
                Page(ui,"HomeTab");
                Assert(ui.Get<Border>("GlobeArea").Background==skin.Backdrop && skin.Backdrop.IsFrozen,"cached globe");
                Render(ui,"standard-"+index);
                foreach(string tab in new[]{"ProfileTab","EditorTab","SettingsTab"}) {
                    Page(ui,tab);
                    Render(ui,"standard-"+index+"-"+tab);
                }
                Page(ui,"SettingsTab");
                toggle.IsChecked=true;
                CheckSkin(ui,skin);
                Assert(vault.NewYear && vault.ThemeId==skin.Id && tunnel.Calls==0,"re-enable winter with same theme");
            }
            Click(ui,"Light");
            var manual=new Desktop(new TestProfiles{ ThemeId=1 },tunnel);
            await manual.Refresh();
            Page(manual,"EditorTab");
            Click(manual,"Create");
            Assert(manual.Get<StackPanel>("Keys").Visibility==Visibility.Visible,"manual editor");
            Click(manual,"Check");
            Assert(!Text(manual,"Feedback").Contains("верный"),"reject blank key fields");
            Render(manual,"manual");
            Render(manual,"manual-small",600,360);
            ui.SetDraft("Пробный профиль",Config.Fixture(Sample,null));
            var text=ui.Get<TextBox>("Editor");
            string before=text.Text;
            Assert(!before.Contains("Key") && !before.Contains("TEST_ONLY"),"hidden input");
            Click(ui,"Check");
            Assert(Text(ui,"Feedback").Contains("верный"),"valid draft");
            text.Text=before.Replace(":51820",":65536");
            Assert(!Text(ui,"Feedback").Contains("верный"),"clear validation result");
            Click(ui,"Save");
            Assert(vault.Values.Count==0 && Text(ui,"Feedback").Contains("Endpoint"),"invalid edit blocked");
            text.Text=before.Replace(":51820",":443");
            vault.Fail=true;
            Click(ui,"Save");
            Assert(vault.Values.Count==0 && !Text(ui,"Feedback").Contains("TEST_ONLY"),"write error redaction");
            vault.Fail=false;
            Click(ui,"Check");
            Render(ui,"edit");
            Click(ui,"Save");
            Assert(vault.Values.Count==1 && vault.Values[0].Profile.Endpoint.EndsWith(":443"),"save and select");
            Render(ui,"ready");
            Page(ui,"ProfileTab");
            Render(ui,"profile-loaded");
            Click(ui,"ProfileEdit");
            Assert(ui.Get<Grid>("Draft").Visibility==Visibility.Visible,"open edit from profile");
            Render(ui,"edit-existing",600,360);
            string unchanged=text.Text;
            Click(ui,"Keepalive");
            Assert(text.Text==unchanged && Text(ui,"Feedback").Contains("уже"),"keep existing interval");
            text.Text=unchanged.Replace("PersistentKeepalive = 25","PersistentKeepalive = 0");
            Click(ui,"Keepalive");
            Assert(text.Text==unchanged,"enable previously disabled keepalive");
            text.Text=unchanged.Replace("PersistentKeepalive = 25","");
            Click(ui,"Keepalive");
            Assert(text.Text.Contains("[Peer]\r\nPersistentKeepalive = 25") && !text.Text.Contains("TEST_ONLY"),"add keepalive in correct section");
            Click(ui,"Check");
            Assert(Text(ui,"Feedback").Contains("верный"),"valid keepalive");
            text.Text=unchanged;
            Click(ui,"SmallMtu");
            Assert(text.Text.Contains("MTU = 1280") && !text.Text.Contains("Key") &&
                vault.Values[0].Profile.Visible==unchanged,"MTU draft only");
            text.Text=text.Text.Replace("1280","1420");
            Click(ui,"SmallMtu");
            Assert(text.Text.Contains("MTU = 1280") && !text.Text.Contains("1420"),"replace existing MTU");
            Click(ui,"EditDns");
            Assert(text.SelectedText=="192.0.2.1","focus configured DNS");
            text.Text=text.Text.Replace("DNS = 192.0.2.1","");
            Click(ui,"EditDns");
            Assert(text.Text.Contains("DNS = ") && !text.Text.Contains("192.0.2.1"),"no invented resolver");
            text.SelectedText="192.0.2.53";
            Click(ui,"Check");
            Assert(Text(ui,"Feedback").Contains("верный") && !text.Text.Contains("TEST_ONLY"),"valid DNS and MTU draft");
            Render(ui,"network-edit",600,360);
            Render(ui,"network-startup",1095,701);
            text.Text=unchanged;
            Click(ui,"Save");
            Page(ui,"ProfileTab");
            Click(ui,"ProfileEdit");
            Click(ui,"Discard");
            Assert(ui.Get<Grid>("Library").Visibility==Visibility.Visible,"back to list");
            ui.SetDraft("Пробный профиль",Config.Fixture(Sample,null));
            Click(ui,"Save");
            Assert(vault.Values.Count==1 && Text(ui,"Feedback").Contains("занято"),"duplicate name");
            ui.Get<TextBox>("Label").Text="Второй профиль";
            Click(ui,"Save");
            var chooser=ui.Get<ComboBox>("Profiles");
            Assert(chooser.Items.Count==2,"two profiles");
            chooser.SelectedIndex=0;
            Assert(text.Text.Contains(":443"),"switch source");
            Page(ui,"SettingsTab"); Click(ui,"Dark"); Page(ui,"HomeTab");
            Render(ui,"ready-dark");
            Page(ui,"EditorTab");
            Render(ui,"editor-dark");
            Render(ui,"editor-compact",600,360);
            var row=(DockPanel)ui.Get<StackPanel>("List").Children[1];
            ((Button)row.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(chooser.SelectedIndex==1 && ui.Get<RadioButton>("HomeTab").IsChecked==true,"select from list");
            chooser.SelectedIndex=0;
            Render(ui,"ready-small",600,360);
            Page(ui,"HomeTab");
            Render(ui,"maximized",1536,822);
            Click(ui,"Ocean");
            Render(ui,"sapphire-startup",1095,701);
            Click(ui,"Dark");
            foreach (Stage s in new[]{Stage.Unavailable,Stage.Starting,Stage.Stopping,Stage.Conflict}) {
                ui.SetState(new Snapshot(s));
                Render(ui,"state-"+s,600,360);
                Assert(!ui.Get<Button>("Power").IsEnabled,"disabled "+s);
                await ui.Power();
                Assert(tunnel.Calls==0,"blocked "+s);
            }
            await ui.Refresh();
            tunnel.Reply=Result.StartupPacketSkipped;
            await ui.Power();
            Assert(Text(ui,"StateTitle")=="Запуск отменён" && Text(ui,"Message").Contains("не отправлен") &&
                Text(ui,"Message").Contains("без защиты"),"separate local wake failure from server silence");
            Render(ui,"rollback-route",1095,701);
            Render(ui,"rollback-route-small",600,300);
            tunnel.Current=new Snapshot(Stage.Running,-1);
            await ui.Power();
            Assert(!Text(ui,"Message").Contains("VPN отключён") && Text(ui,"PowerLabel")=="Отключить" &&
                Text(ui,"Message").Contains("не подтверждена"),"failed rollback does not claim traffic is unprotected");
            tunnel.Current=new Snapshot(Stage.Absent);
            await ui.Refresh();
            int checks=tunnel.Checks;
            foreach(var outcome in new[]{Result.TxOnlyStopped,Result.NoTrafficStopped,Result.RxStopped,
                Result.DifferentPeerStopped,Result.StartupPacketSkipped,Result.RollbackCleanup,Result.NoReplyStopped}) {
                tunnel.Reply=outcome;
                await ui.Power();
                int prior=tunnel.Calls;
                await ui.Refresh();
                var report=await ui.Diagnose();
                Assert(ui.Get<Button>("Diagnose").Visibility==Visibility.Visible && report!=null &&
                    report==Wire.LastAttempt(outcome) && report.Contains("Последняя попытка") &&
                    !report.Contains("TEST_ONLY") && !report.Contains("gateway.invalid") &&
                    tunnel.Calls==prior && tunnel.Checks==checks,"private offline failure details "+outcome);
                if(outcome==Result.TxOnlyStopped) Render(ui,"rollback-tx",1095,701);
                Render(ui,"failure-"+outcome,600,300);
            }
            chooser.SelectedIndex=1;
            Assert(await ui.Diagnose()==null && ui.Get<Button>("Diagnose").Visibility==Visibility.Collapsed,
                "previous attempt cleared after profile switch");
            chooser.SelectedIndex=0;
            tunnel.Reply=Result.NoReplyStopped;
            await ui.Power();
            Assert(Text(ui,"StateTitle")=="Запуск отменён" && Text(ui,"Message").Contains("без защиты") &&
                Text(ui,"PowerLabel")=="Подключить","clear fail-open warning");
            Render(ui,"rollback",1095,701);
            Render(ui,"rollback-small",600,300);
            tunnel.Current=new Snapshot(Stage.Running,-1);
            await ui.Refresh();
            Assert(!Text(ui,"Message").Contains("VPN отключён") && Text(ui,"PowerLabel")=="Отключить","obsolete rollback warning cleared");
            tunnel.Current=new Snapshot(Stage.Absent);
            await ui.Refresh();
            tunnel.Reply=Result.Canceled;
            await ui.Power();
            Assert(Text(ui,"Message").Contains("отменено"),"UAC cancellation");
            tunnel.Reply=Result.Done; tunnel.Ignore=true;
            await ui.Power();
            Assert(Text(ui,"Message").Contains("не подтверждено"),"command success not enough");
            tunnel.Ignore=false; tunnel.Throw=true;
            await ui.Power();
            Assert(!Text(ui,"Message").Contains("TEST_ONLY") && Text(ui,"StateTitle").Contains("неизвестен"),"launch exception");
            Render(ui,"unknown",600,360);
            tunnel.Throw=false; tunnel.FailRead=true;
            await ui.Refresh();
            Assert(Text(ui,"StateTitle").Contains("неизвестен"),"service exception");
            var savedCalls=tunnel.Calls;
            await ui.Power();
            Assert(tunnel.Calls==savedCalls && await ui.Diagnose()==null,"unknown state never uninstalls");
            tunnel.FailRead=false;
            await ui.Refresh();
            tunnel.Pause = new ManualResetEventSlim(false);
            int previous=tunnel.Calls;
            var first=ui.Power();
            await ui.Power();
            Assert(!ui.Get<Button>("Power").IsEnabled,"prevent duplicate click");
            Assert(Text(ui,"Message").Contains("без защиты"),"warn before automatic disconnect");
            Render(ui,"startup-pending",1095,701);
            Render(ui,"startup-pending-small",600,300);
            tunnel.Pause.Set();
            await first;
            tunnel.Pause=null;
            Assert(tunnel.Calls==previous+1 && tunnel.Sent==vault.Values[0].Id,"one command with selected id");
            Assert(Text(ui,"StateDetail").Contains("Ожидаем"),"service without handshake");
            long now=0;
            ui.Ticks=()=>now;
            ui.SetState(new Snapshot(Stage.Running,-1));
            ui.SetState(new Snapshot(Stage.Running,0));
            now=19L*System.Diagnostics.Stopwatch.Frequency;
            ui.SetState(new Snapshot(Stage.Running,0));
            Assert(Text(ui,"StateDetail").Contains("Ожидаем"),"handshake grace window");
            now=20L*System.Diagnostics.Stopwatch.Frequency;
            ui.SetState(new Snapshot(Stage.Running,0));
            Assert(Text(ui,"StateTitle")=="Нет обмена ключами" && Text(ui,"Message").Contains("UDP"),"no reply after 20s");
            Render(ui,"no-reply",600,360);
            Render(ui,"no-reply-startup",1095,701);
            Render(ui,"no-reply-full");
            ui.SetState(new Snapshot(Stage.Running,DateTimeOffset.UtcNow.ToUnixTimeSeconds()+360));
            Assert(!Text(ui,"StateTitle").Contains("ответил"),"future timestamp");
            ui.SetState(new Snapshot(Stage.Running,DateTimeOffset.UtcNow.ToUnixTimeSeconds()-181));
            Assert(Text(ui,"StateDetail").Contains("Нет свежего"),"stale response");
            ui.SetState(new Snapshot(Stage.Running,DateTimeOffset.UtcNow.ToUnixTimeSeconds()-5));
            Assert(Text(ui,"StateTitle").Contains("ответил"),"recent handshake");
            Render(ui,"live-simulation");
            Render(ui,"live-small",600,360);
            savedCalls=tunnel.Calls;
            foreach(var verdict in new[]{Result.Canceled,Result.NoTool,Result.NoReply,Result.Stale,Result.NoStats,Result.Recent}) {
                tunnel.Health=verdict;
                Assert((await ui.Diagnose()).Contains(Wire.Explain(verdict)) && tunnel.Calls==savedCalls,"read only "+verdict);
            }
            tunnel.Throw=true;
            Assert(!(await ui.Diagnose()).Contains("TEST_ONLY"),"diagnosis errors are redacted");
            tunnel.Throw=false;
            tunnel.CheckPause=new ManualResetEventSlim(false);
            var pendingCheck=ui.Diagnose();
            Assert(await ui.Diagnose()==null && ui.Get<Button>("Power").IsEnabled,"duplicate check blocked, stop enabled");
            await ui.Power();
            tunnel.CheckPause.Set();
            Assert(await pendingCheck==null && await ui.Diagnose()==null,"discard late result after stop");
            tunnel.CheckPause=null;
            await ui.Power();
            await ui.Power();
            Assert(Text(ui,"StateTitle")=="Отключено","stop");
            tunnel.Reply=Result.Awaiting;
            await ui.Power();
            Assert(Text(ui,"Message").Contains("Диагностика") && Text(ui,"StateDetail").Contains("ответа не было"),"no initial response");
            tunnel.Health=Result.Recent;
            await ui.Diagnose();
            Assert(Text(ui,"StateDetail").Contains("сервер ответил") && !Text(ui,"Message").Contains("Пока нет"),"clear startup warning after new reply");
            tunnel.Reply=Result.Done;
            await ui.Power();
            for(int i=0;i<250;i++) {
                await ui.Power();
                Assert(Text(ui,"PowerLabel")=="Отключить" && !chooser.IsEnabled,"toggle on");
                await ui.Power();
                Assert(Text(ui,"PowerLabel")=="Подключить" && chooser.IsEnabled,"toggle off");
            }
            Render(ui,"compact",600,360);
            foreach(string tab in tabs) {
                Page(ui,tab);
                Render(ui,"mid-"+tab,870,580);
            }
            if(releaseFrames) ReviewFrames();
            await Languages();
            Console.WriteLine("Minimum sampled foreground/background contrast {0:F2}:1",minimumContrast);
            Console.WriteLine("Passed {0} assertions including 250 simulated connection cycles and offscreen WPF.",assertions);
        }
        [STAThread]
        public static int Main(string[] args) {
            Lang.Code="ru";
            output=args[0];
            releaseFrames=args.Length>1 && args[1]=="--release-frames";
            int result=1;
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var dispatcher=Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame=new DispatcherFrame();
            dispatcher.BeginInvoke(new Action(async delegate {
                try { await Exercise(); result=0; }
                catch (Exception ex) { Console.WriteLine(ex.ToString()); }
                finally { frame.Continue=false; }
            }));
            Dispatcher.PushFrame(frame);
            app.Shutdown();
            return result;
        }
    }
}
#endif
