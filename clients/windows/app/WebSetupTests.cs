using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;

namespace Wavernix {
    // All probes, network I/O, trust providers and process starts are simulated.
    internal static class WebSetupTests {
        const Missing Both=Missing.Framework|Missing.WireGuard;
        static int checks;
        static void Check(bool value,string label) {
            if(!value) throw new Exception(label);
            checks++;
        }
        static void Plans() {
            Check(WebSetup.Plan(528039,true,true)==Missing.Framework,"pre-4.8");
            Check(WebSetup.Plan(528040,true,true)==Missing.None,"4.8");
            Check(WebSetup.Plan(533320,true,true)==Missing.None,"4.8.1");
            Check(WebSetup.Plan(0,false,false)==Both,"both missing");
            Check(WebSetup.Plan(528049,false,true)==Missing.WireGuard,"no manager");
            Check(WebSetup.Plan(528049,true,false)==Missing.WireGuard,"no tool");
            foreach(var plan in new[]{Missing.None,Missing.Framework,Missing.WireGuard,Both}) {
                int calls=0;
                var state=plan;
                int result=WebSetup.Run(plan,()=>state,item=>{
                    Check((state&item)!=0 && (item!=Missing.WireGuard || state==Missing.WireGuard),"only approved, .NET first");
                    calls++; state &= ~item; return 0;
                });
                Check(result==0 && calls==(plan==Both ? 2 : plan==Missing.None?0:1),"no duplicate downloads");
            }
            foreach(int rc in new[]{3010,1641,1223,1602,1603,1618}) {
                int calls=0;
                int result=WebSetup.Run(Both,()=>Both,item=>{calls++;return rc;});
                Check(calls==1 && result==(rc==1641?3010:rc==1223||rc==1602?2:rc),"stop on reboot, cancel or error");
            }
            Check(WebSetup.Run(Both,()=>Both,item=>0)==-1,"vendor success without installation");
            Check(WebSetup.Run(Missing.Framework,()=>Both,item=>{throw new Exception();})==-1,"unapproved change");
            Check(WebSetup.Run(Both,()=>Missing.None,item=>{throw new Exception();})==0,"already repaired");
        }
        static void Files(string root) {
            Check(new Uri(WebSetup.NetUrl).Host=="download.visualstudio.microsoft.com" &&
                  WebSetup.NetUrl.StartsWith("https://") && WebSetup.WgUrl=="https://download.wireguard.com/windows-client/wireguard-amd64-1.1.1.msi","fixed endpoints");
            string sha="7BFED60AD61B785C914B38B61555A975488E1D3EC472DBFB2FCDF498FCA75242";
            Check(WebSetup.Accepted(Missing.WireGuard,true,null,sha) &&
                 !WebSetup.Accepted(Missing.WireGuard,false,null,sha) &&
                 !WebSetup.Accepted(Missing.WireGuard,true,null,"0"+sha.Substring(1)),"wireguard pin and signature");
            Check(WebSetup.Accepted(Missing.Framework,true,"Microsoft Corporation",null) &&
                 !WebSetup.Accepted(Missing.Framework,false,"Microsoft Corporation",null) &&
                 !WebSetup.Accepted(Missing.Framework,true,"Microsoft Corporation Test",null),"publisher and trust");
            var file=Path.Combine(root,"test & demo.msi");
            var cmd=WebSetup.Command(Missing.WireGuard,file,root);
            Check(!cmd.UseShellExecute && cmd.FileName==Path.Combine(root,"msiexec.exe") &&
                cmd.Arguments=="/i \""+file+"\" /passive /norestart DO_NOT_LAUNCH=1","fixed MSI command");
            var net=WebSetup.Command(Missing.Framework,Path.Combine(root,"ndp48.exe"),root);
            Check(net.Verb=="runas" && net.UseShellExecute && net.Arguments=="/norestart","normal UAC");
            try { WebSetup.Command(Missing.WireGuard,file+"\" /bad",root); throw new Exception("injection"); }
            catch(InvalidDataException) {checks++;}
            foreach(int size in new[]{0,2,4,10,-2,-1,3}) {
                using(var output=new MemoryStream()) {
                    try {
                        WebSetup.Copy(new MemoryStream(new byte[3]),output,size,4,CancellationToken.None,n=>{});
                        Check((size==3 || size==-1) && output.Length==3,"exact or chunked");
                    } catch(InvalidDataException) { Check(size!=3 && size!=-1,"bad content length"); }
                }
            }
            try { WebSetup.Copy(new MemoryStream(new byte[5]),Stream.Null,-1,4,CancellationToken.None,n=>{});throw new Exception("too big"); }
            catch(InvalidDataException) {checks++;}
            using(var cancel=new CancellationTokenSource()) {
                try {
                    WebSetup.Stage(root,Missing.Framework,s=>{s.WriteByte(1);cancel.Cancel();},
                        (p,s)=>{throw new Exception("verify after cancel");},p=>{throw new Exception("launch");},cancel.Token);
                    throw new Exception("ignore cancel");
                } catch(OperationCanceledException) { checks++; }
            }
            Check(Directory.GetFileSystemEntries(root).Length==0,"cancel cleanup");
        }
        static void Simulate(string root,string language,int scenario) {
            Lang.Code=language;
            Check(WebSetup.Explain(Missing.None)=="" && WebSetup.Explain(Both).Contains(".NET Framework 4.8") &&
                  !WebSetup.Explain(Missing.WireGuard).Contains(".NET Framework"),"consent scoped");
            foreach(var key in "WebRestart WebInvalid WebNetwork WebFailure WebUac WebInstall WebVerify WebCancel WebDownload".Split(' '))
                Check(Lang.T(key).Length>0,"translated "+key);
            var state=Both;
            int launches=0;
            string last;
            int result=WebSetup.Progress(Both,()=>state,()=>root,(item,s,t,report)=>{
                if(scenario==1) throw new WebException();
                s.WriteByte(123);
            },(item,p,s)=>s.ReadByte()==123 && scenario!=2,(item,p)=>{
                launches++;
                if(scenario==3) return 3010;
                state &= ~item; return 0;
            },out last);
            Check(result==new[]{0,-4,-3,3010}[scenario] && launches==new[]{2,0,0,1}[scenario],"simulated setup "+scenario);
            Check(Directory.GetFileSystemEntries(root).Length==0,"package cleanup");
        }
        static void Payload(string path,string client,string root) {
            var a=Assembly.Load(File.ReadAllBytes(path));
            Check(a.GetType("Wavernix.WebSetup")!=null && a.EntryPoint.DeclaringType.Name=="Setup","web installer entry");
            var bytes=File.ReadAllBytes(client);
            using(var data=a.GetManifestResourceStream("Payload"))
            using(var digest=new StreamReader(a.GetManifestResourceStream("Digest"))) {
                string hash=digest.ReadToEnd().Trim();
                Check(hash==Setup.Hash(new MemoryStream(bytes)),"client checksum");
                Setup.Replace(root,data,hash);
            }
            string target=Path.Combine(root,"Wavernix.exe");
            Check(File.ReadAllBytes(target).SequenceEqual(bytes),"installed client identical");
            File.Delete(target);
        }
        [STAThread] public static int Main(string[] args) {
            var root=Path.Combine(Path.GetDirectoryName(args[0]),"offline-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                Plans(); Files(root); Payload(args[0],args[1],root);
                for(int i=0;i<4;i++) Simulate(root,i%2==0?"ru":"en",i);
                Directory.Delete(root);
                Console.WriteLine("WebSetup: "+checks+" offline checks passed. No external files, downloads, registry probes or vendor processes.");
                return 0;
            } catch(Exception e) { Console.WriteLine(e);return 1; }
        }
    }
}
