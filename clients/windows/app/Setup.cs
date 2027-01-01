using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
#if SETUP
[assembly: AssemblyTitle("Wavernix Setup")]
[assembly: AssemblyProduct("Wavernix")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]
#endif
namespace Wavernix {
    internal static class Setup {
        internal static string Hash(Stream stream) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        internal static void Check(string path) {
            if((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException();
        }
        // Only the bundled EXE is replaceable. No arbitrary destinations, shell or user data.
        internal static void Replace(string root,Stream payload,string checksum) {
            string target=Path.Combine(root,"Wavernix.exe");
            string backup=Path.Combine(root,"Wavernix.previous.exe");
            string temp=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");
            Check(root); Check(target); Check(backup);
            if(File.Exists(target)) {
                var old=FileVersionInfo.GetVersionInfo(target);
                if(old.ProductName!="Wavernix" || old.OriginalFilename!="Wavernix.exe" ||
                   AssemblyName.GetAssemblyName(target).Version>new Version(1,1,0,0)) throw new InvalidDataException();
            }
            bool staged=false;
            try {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                    staged=true;
                    payload.CopyTo(output);
                    output.Flush(true); output.Position=0;
                    if(output.Length==0 || Hash(output)!=checksum) throw new InvalidDataException();
                }
                Check(temp);
                using(var hold=new FileStream(temp,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
                    if(Hash(hold)!=checksum || FileVersionInfo.GetVersionInfo(temp).ProductName!="Wavernix" ||
                       AssemblyName.GetAssemblyName(temp).Version!=new Version(1,1,0,0)) throw new InvalidDataException();
                }
                // ReplaceFile requires exclusive access to the staged file on Windows.
                Check(temp); Check(target); Check(backup);
                bool upgrade=File.Exists(target);
                if(upgrade) File.Replace(temp,target,backup);
                else File.Move(temp,target);
                staged=false;
                try {
                    using(var installed=File.OpenRead(target))
                        if(Hash(installed)!=checksum) throw new InvalidDataException();
                } catch {
                    if(upgrade) File.Replace(backup,target,null);
                    throw;
                }
            } finally { if(staged && File.Exists(temp)) File.Delete(temp); }
        }
#if SETUP
        [STAThread] public static int Main(string[] args) {
            try {
                bool update=args.Length==1 && (args[0]=="--update-ru" || args[0]=="--update-en");
                if(args.Length>0 && !update) return 1;
                if(update) Lang.Code=args[0].Substring(9);
                var root=AppDomain.CurrentDomain.BaseDirectory;
                if(!System.Text.RegularExpressions.Regex.IsMatch(root,@"\A[A-Za-z]:\\") ||
                    new DriveInfo(root.Substring(0,1)).DriveType!=DriveType.Fixed) throw new IOException();
                for(var folder=new DirectoryInfo(root);folder!=null;folder=folder.Parent) Check(folder.FullName);
                using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
                    if(new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
                        System.Security.Principal.WindowsBuiltInRole.Administrator)) throw new UnauthorizedAccessException();
                string prompt=Lang.T("Confirm")+"\n\n"+root;
#if WEB_SETUP
                var plan=WebSetup.Detect();
                prompt+=WebSetup.Explain(plan);
#endif
                if(MessageBox.Show(prompt,Lang.T("Installer")+" 1.1.0",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return 2;
                using(var gate=new Mutex(false,@"Local\WhiteVPN.Window.v1")) {
                    try {if(!gate.WaitOne(4000)) throw new IOException();} catch(AbandonedMutexException) {}
                    try {
#if WEB_SETUP
                        int result=WebSetup.Ensure(plan);
                        if(result!=0) return result;
#endif
                        var app=Assembly.GetExecutingAssembly();
                        using(var payload=app.GetManifestResourceStream("Payload"))
                        using(var digest=new StreamReader(app.GetManifestResourceStream("Digest")))
                            Replace(root,payload,digest.ReadToEnd().Trim());
                    } finally {gate.ReleaseMutex();}
                }
                MessageBox.Show(Lang.T("Installed"),Lang.T("Installer"));
                return 0;
            } catch {MessageBox.Show(Lang.T("InstallError"),Lang.T("Installer"));return 1;}
        }
#endif
    }
}
