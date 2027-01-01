using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Diagnostics;
using System.ServiceProcess;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Wavernix {
    internal enum Stage { Absent, Starting, Running, Stopping, Stopped, Conflict, Unavailable, AdapterActive, Unknown }
    internal enum Result {
        Done=0, Canceled=2, Denied=3, Missing=4, Busy=5, Failed=6, TimedOut=7,
        Conflict=8, Storage=9, BadProfile=10, Changed=11, Cleanup=12, NoService=13, Handshake=14,
        NoReply=15, Stale=16, NoStats=17, NoTool=18, Clock=19, Recent=20, Pending=21, Awaiting=22,
        NoReplyStopped=23, RollbackFailed=24, RollbackCleanup=25, StartupPacketSkipped=26,
        NoTrafficStopped=27, TxOnlyStopped=28, RxStopped=29, DifferentPeerStopped=30
    }
    internal enum Traffic { Unknown, Idle, TxOnly, Received, DifferentPeer }
    internal class Snapshot {
        internal Stage State;
        internal long Handshake;
        internal Snapshot(Stage state, long handshake = -1) {
            State=state; Handshake=handshake;
        }
    }

    internal interface ITunnel {
        Snapshot Inspect();
        Result Change(string id, bool start);
        LinkCheck Diagnose();
    }

    internal static class Wire {
        internal const string Name = "WhiteVPNLink";
        internal const string Service = "WireGuardTunnel$" + Name;
        internal static long ParseHandshake(string output) {
            if (String.IsNullOrWhiteSpace(output)) return -1;
            var match = Regex.Match(output.Trim(),@"\A\S+[ \t]+([0-9]{1,12})\z");
            long result;
            return match.Success && Int64.TryParse(match.Groups[1].Value,out result) ? result : -1;
        }
        // "wg show <name> transfer" has exactly one row for this client's single peer.
        // Never send keys, addresses or byte counts back to the UI.
        internal static Traffic ParseTraffic(Config profile,string output) {
            if(String.IsNullOrWhiteSpace(output) || output.Length>160) return Traffic.Unknown;
            var row=Regex.Match(output.Trim(),@"\A(\S+)[ \t]+([0-9]{1,20})[ \t]+([0-9]{1,20})\z");
            ulong rx,tx;
            if(!row.Success || !UInt64.TryParse(row.Groups[2].Value,out rx) ||
               !UInt64.TryParse(row.Groups[3].Value,out tx)) return Traffic.Unknown;
            if(!profile.MatchesPeer(row.Groups[1].Value)) return Traffic.DifferentPeer;
            return rx>0 ? Traffic.Received : tx>0 ? Traffic.TxOnly : Traffic.Idle;
        }
        internal static Result StoppedReason(bool queued,Traffic traffic) {
            if(!queued) return Result.StartupPacketSkipped;
            switch(traffic) {
                case Traffic.Idle: return Result.NoTrafficStopped;
                case Traffic.TxOnly: return Result.TxOnlyStopped;
                case Traffic.Received: return Result.RxStopped;
                case Traffic.DifferentPeer: return Result.DifferentPeerStopped;
                default: return Result.NoReplyStopped;
            }
        }
        internal static bool IsRollback(Result r) {
            return r==Result.NoReplyStopped || r==Result.StartupPacketSkipped || r==Result.RollbackCleanup ||
                r==Result.NoTrafficStopped || r==Result.TxOnlyStopped || r==Result.RxStopped || r==Result.DifferentPeerStopped;
        }
        internal static string LastAttempt(Result r) {
            string note;
            switch(r) {
                case Result.TxOnlyStopped:
                    note=Lang.T("Tunnel0");
                    break;
                case Result.NoTrafficStopped:
                    note=Lang.T("Tunnel1");
                    break;
                case Result.RxStopped:
                    note=Lang.T("Tunnel2");
                    break;
                case Result.DifferentPeerStopped:
                    note=Lang.T("Tunnel3");
                    break;
                case Result.StartupPacketSkipped:
                    note=Lang.T("Tunnel4");
                    break;
                case Result.RollbackCleanup:
                    note=Lang.T("Tunnel5");
                    break;
                case Result.NoReplyStopped:
                    note=Lang.T("Tunnel6");
                    break;
                default: return null;
            }
            return Lang.T("Tunnel7")+note+
                Lang.T("Tunnel8");
        }
        internal static bool Matches(string command, string exe, string config) {
            if (String.IsNullOrWhiteSpace(command)) return false;
            return Regex.IsMatch(command,@"\A"+Quoted(exe)+@"[ \t]+/tunnelservice[ \t]+"+Quoted(config)+@"\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        static string Quoted(string path) {
            if (String.IsNullOrEmpty(path) || path.IndexOf('"') >= 0) return "(?!)";
            string s = Regex.Escape(path);
            return path.Contains(" ") ? "\""+s+"\"" : "(?:\""+s+"\"|"+s+")";
        }
        internal static string HelperArguments(string id,bool start) {
            if (!start) return "--stop";
            if (!Entry.ValidId(id)) throw new Problem(Lang.T("Tunnel9"));
            return "--start " + id;
        }
        internal static Result ReplyStatus(long stamp,long now) {
            if (stamp<0) return Result.NoStats;
            if (stamp==0) return Result.NoReply;
            if (stamp>now) return Result.Clock;
            return now-stamp<=180 ? Result.Recent : Result.Stale;
        }
        internal static string Explain(Result r) {
            switch(r) {
                case Result.Canceled: return Lang.T("Tunnel10");
                case Result.Denied: return Lang.T("Tunnel11");
                case Result.Missing: return Lang.T("Tunnel12");
                case Result.Busy: return Lang.T("Tunnel13");
                case Result.TimedOut: return Lang.T("Tunnel14");
                case Result.Conflict: return Lang.T("Tunnel15");
                case Result.Storage: return Lang.T("Tunnel16");
                case Result.BadProfile: return Lang.T("Tunnel17");
                case Result.Changed: return Lang.T("Tunnel18");
                case Result.Cleanup: return Lang.T("Tunnel19");
                case Result.NoService: return Lang.T("Tunnel20");
                case Result.NoReply: return Lang.T("Tunnel21");
                case Result.Stale: return Lang.T("Tunnel22");
                case Result.Clock: return Lang.T("Tunnel23");
                case Result.NoStats: return Lang.T("Tunnel24");
                case Result.NoTool: return Lang.T("Tunnel25");
                case Result.Recent: return Lang.T("Tunnel26");
                case Result.Awaiting: return Lang.T("Tunnel27");
                case Result.NoReplyStopped: return Lang.T("Tunnel28");
                case Result.StartupPacketSkipped: return Lang.T("Tunnel29");
                case Result.NoTrafficStopped: return Lang.T("Tunnel30");
                case Result.TxOnlyStopped: return Lang.T("Tunnel31");
                case Result.RxStopped: return Lang.T("Tunnel32");
                case Result.DifferentPeerStopped: return Lang.T("Tunnel33");
                case Result.RollbackFailed: return Lang.T("Tunnel34");
                case Result.RollbackCleanup: return Lang.T("Tunnel35");
                case Result.Pending: return Lang.T("Tunnel36");
                case Result.Handshake: case Result.Done: return "";
                default: return Lang.T("Tunnel37");
            }
        }
    }

    internal sealed class WindowsTunnel : ITunnel {
        readonly string exe;
        readonly string manager;
        readonly string wg;
        readonly ServiceFiles files;
        internal WindowsTunnel(string application) {
            exe = application;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!Path.IsPathRooted(root)) throw new Problem(Lang.T("Tunnel38"));
            manager = Path.Combine(root,@"WireGuard\wireguard.exe");
            wg = Path.Combine(root,@"WireGuard\wg.exe");
            files = new ServiceFiles(root);
        }
        internal static bool Elevated {
            get {
                using (var identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }
        // A service may disappear before the network adapter finishes shutting down.
        internal static Stage Reconcile(Stage status,Func<bool?> active) {
            if (status!=Stage.Absent && status!=Stage.Unavailable && status!=Stage.Stopped) return status;
            try {
                bool? up=active();
                return !up.HasValue ? Stage.Unknown : up.Value ? Stage.AdapterActive : status;
            }
            catch { return Stage.Unknown; }
        }
        internal static bool? IsActive(OperationalStatus status,bool hasIP) {
            if (status==OperationalStatus.Up) return true;
            if (!hasIP || status==OperationalStatus.Down || status==OperationalStatus.NotPresent ||
                status==OperationalStatus.LowerLayerDown) return false;
            return null;
        }
        static bool? AdapterState() {
            bool unknown=false;
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                if (!String.Equals(nic.Name,Wire.Name,StringComparison.OrdinalIgnoreCase)) continue;
                bool? active=IsActive(nic.OperationalStatus,nic.Supports(NetworkInterfaceComponent.IPv4) ||
                    nic.Supports(NetworkInterfaceComponent.IPv6));
                if (active==true) return true;
                if (!active.HasValue) unknown=true;
            }
            return unknown ? (bool?)null : false;
        }
        Stage State() { return Reconcile(ServiceState(),AdapterState); }
        Stage ServiceState() {
            try {
                using (var service = new ServiceController { ServiceName=Wire.Service }) {
                    var status = service.Status;
                    var cmd = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+Wire.Service,"ImagePath",null) as string;
                    if (!Wire.Matches(cmd,manager,files.FilePath)) return Stage.Conflict;
                    switch (status) {
                        case ServiceControllerStatus.Running: return Stage.Running;
                        case ServiceControllerStatus.StartPending: return Stage.Starting;
                        case ServiceControllerStatus.StopPending: return Stage.Stopping;
                        case ServiceControllerStatus.Stopped: return Stage.Stopped;
                        default: return Stage.Unknown;
                    }
                }
            } catch (InvalidOperationException ex) {
                var cause = ex.InnerException as Win32Exception;
                if (cause != null && cause.NativeErrorCode == 1060)
                    return File.Exists(manager) ? Stage.Absent : Stage.Unavailable;
                return Stage.Unknown;
            } catch { return Stage.Unknown; }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ServiceStatus {
            internal uint Type, State, Controls, Win32Exit, ServiceExit, Checkpoint, WaitHint, Pid, Flags;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll",ExactSpelling=true)]
        static extern bool QueryServiceStatusEx(SafeHandle service,int level,out ServiceStatus status,int length,out int needed);
        static uint ServicePid() {
            try {
                using(var service=new ServiceController(Wire.Service))
                using(var handle=service.ServiceHandle) {
                    ServiceStatus status;
                    int needed;
                    return QueryServiceStatusEx(handle,0,out status,Marshal.SizeOf(typeof(ServiceStatus)),out needed)
                        && status.State==(uint)ServiceControllerStatus.Running ? status.Pid : 0;
                }
            } catch { return 0; }
        }
        static bool OtherTunnel() {
            var services = ServiceController.GetServices();
            try {
                return services.Any(s => s.ServiceName.StartsWith("WireGuardTunnel$",StringComparison.OrdinalIgnoreCase)
                    && s.Status != ServiceControllerStatus.Stopped);
            } finally { foreach (var s in services) s.Dispose(); }
        }
        static int RunTool(string file,string arguments,bool query,out string reply) {
            reply = "";
            LocalFiles.CheckPath(file);
            using (var p = new Process()) {
                p.StartInfo = new ProcessStartInfo(file,arguments) {
                    UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(file),
                    RedirectStandardOutput=true, RedirectStandardError=true
                };
                if (!p.Start()) return -1;
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(query ? 2000 : 20000)) {
                    if (query) { try { p.Kill(); } catch {} }
                    return -2;
                }
                if (query && p.ExitCode == 0 && Task.WaitAll(new Task[]{stdout,stderr},1000))
                    reply = stdout.Result;
                return p.ExitCode;
            }
        }
        long Probe() {
            string value;
            try {
                if (RunTool(wg,"show "+Wire.Name+" latest-handshakes",true,out value) == 0)
                    return Wire.ParseHandshake(value);
            } catch {}
            return -1;
        }
        Traffic ReadTraffic(Config profile) {
            string value;
            return RunTool(wg,"show "+Wire.Name+" transfer",true,out value)==0
                ? Wire.ParseTraffic(profile,value) : Traffic.Unknown;
        }
        public Snapshot Inspect() {
            Stage state = State();
            // This service always uses .conf.dpapi. Reading wg statistics requires
            // elevation. Never launch wg.exe every four seconds without permission.
            return new Snapshot(state,state==Stage.Running && Elevated ? Probe() : -1);
        }

        // The ordinary UI runs asInvoker. Only one fixed operation is sent to the
        // elevated process. No user-supplied filename or secret is passed to it.
        public LinkCheck Diagnose() {
            if (State()!=Stage.Running) return new LinkCheck(Result.Changed);
            var result=Elevated ? CheckReply() : InvokeHelper("--diagnose");
            if (result==Result.Done || result==Result.Handshake) result=Result.NoStats;
            var check=new LinkCheck(result);
            if(result==Result.Recent || result==Result.Stale || result==Result.NoReply ||
               result==Result.NoStats || result==Result.NoTool || result==Result.Clock)
                check.ReadAdapter();
            return check;
        }
        Result CheckReply() {
            if (!Elevated) return Result.Denied;
            var state=State();
            if (state==Stage.Conflict) return Result.Conflict;
            if (state!=Stage.Running) return Result.Changed;
            if (!File.Exists(wg)) return Result.NoTool;
            long stamp=Probe();
            if (State()!=Stage.Running) return Result.Changed;
            return Wire.ReplyStatus(stamp,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        public Result Change(string id,bool start) {
            return InvokeHelper(Wire.HelperArguments(id,start));
        }
        Result InvokeHelper(string arguments) {
            try {
                var info = new ProcessStartInfo(exe,arguments) {
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(exe)
                };
                using (var helper = Process.Start(info)) {
                    if (helper == null) return Result.Failed;
                    helper.WaitForExit();
                    return Enum.IsDefined(typeof(Result),helper.ExitCode) ? (Result)helper.ExitCode : Result.Failed;
                }
            } catch (Win32Exception error) { return error.NativeErrorCode == 1223 ? Result.Canceled : Result.Denied; }
            catch { return Result.Failed; }
        }

        internal Result Manage(string[] args,IProfiles vault) {
            if (!Elevated) return Result.Denied;
            if (args.Length==1 && args[0]=="--diagnose") return CheckReply();
            bool start = args.Length == 2 && args[0] == "--start" && Entry.ValidId(args[1]);
            if (!start && !(args.Length == 1 && args[0] == "--stop")) return Result.Denied;
            if (!File.Exists(manager)) return Result.Missing;
            Entry entry = null;
            if (start) {
                try { entry = vault.Get(args[1]); }
                catch { return Result.BadProfile; }
            }
            using (var gate = new Mutex(false,@"Global\WhiteVPN.Link.Operation.v1")) {
                try { if (!gate.WaitOne(0)) return Result.Busy; } catch (AbandonedMutexException) {}
                try {
                    var flow = new ServiceFlow {
                        Read=State, Pid=ServicePid, Other=OtherTunnel, Prepare=files.Prepare, Cleanup=files.Cleanup,
                        Probe=Probe, Counters=ReadTraffic, Wake=StartupPacket.TrySend, Delay=Thread.Sleep, Run=delegate(string command) {
                            string ignored;
                            return RunTool(manager,command,false,out ignored);
                        }
                    };
                    return flow.Apply(start,entry,files.FilePath);
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }

    // One state transition path for real service operations and isolated tests.
    internal sealed class ServiceFlow {
        internal Func<Stage> Read;
        internal Func<uint> Pid;
        internal Func<bool> Other;
        internal Action<Config> Prepare;
        internal Action Cleanup;
        internal Func<string,int> Run;
        internal Func<long> Probe;
        internal Func<Config,Traffic> Counters;
        Traffic Sample(Config profile) {
            try { return Counters!=null ? Counters(profile) : Traffic.Unknown; }
            catch { return Traffic.Unknown; }
        }
        internal Func<Config,Func<bool>,bool> Wake;
        internal Action<int> Delay;

        // Keep the same elevated operation and mutex throughout startup. A missing
        // statistic, a replaced service or ANY handshake must never trigger teardown.
        Result CheckStart(Config profile) {
            uint pid=profile.DefaultRoute && Pid!=null ? Pid() : 0;
            int[] delays=pid==0 ? new[]{0,900,900,900} : new[]{0,900,900,900,1700,2600,3000,3500,3500,3000};
            int zeros=0;
            bool sent=false,retried=false;
            int waited=0,queuedAt=0;
            long stamp=-1;
            foreach(int delay in delays) {
                if(delay!=0) Delay(delay);
                waited+=delay;
                var state=Read();
                if(state==Stage.Conflict) return Result.Conflict;
                if(state!=Stage.Running) return Result.NoService;
                if(pid!=0 && Pid()!=pid) return Result.Changed;
                stamp=Probe();
                if(stamp>0) {
                    long age=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-stamp;
                    if(Read()!=Stage.Running) return Result.NoService;
                    if(pid!=0 && Pid()!=pid) return Result.Changed;
                    return age>=0 && age<=30 ? Result.Handshake : Result.Done;
                }
                if(stamp==0) {
                    zeros++;
                    // Queue only through the verified interface. Once the adapter has
                    // settled, allow one retry if both counters still read zero.
                    if(pid!=0 && Wake!=null && waited<=10000) {
                        if(sent) {
                            if(retried || waited-queuedAt<4000) continue;
                            retried=true;
                            if(Sample(profile)!=Traffic.Idle) continue;
                        }
                        if(Read()!=Stage.Running || Pid()!=pid) return Result.Changed;
                        try {
                            if(Wake(profile,()=>Read()==Stage.Running && Pid()==pid)) {
                                sent=true;
                                queuedAt=waited;
                            }
                        } catch { /* No unbound fallback. Keep checking for a handshake. */ }
                    }
                }
            }
            if(Read()!=Stage.Running) return Result.NoService;
            if(stamp<0) return Result.NoStats;
            if(pid==0 || zeros<3) return Result.Awaiting;
            if(Pid()!=pid) return Result.Changed;
            // Collect counters before the last probe, never between that probe and stop.
            Traffic traffic=sent ? Sample(profile) : Traffic.Unknown;
            if(Read()!=Stage.Running || Pid()!=pid) return Result.Changed;
            // Last check directly before rollback handles a late server response.
            stamp=Probe();
            if(stamp<0) return Result.NoStats;
            if(stamp>0) {
                if(Read()!=Stage.Running || Pid()!=pid) return Result.Changed;
                return Wire.ReplyStatus(stamp,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==Result.Recent ? Result.Handshake : Result.Done;
            }
            if(Read()!=Stage.Running || Pid()!=pid) return Result.Changed;
            try {
                var result=Stop();
                if(result==Result.Done) return Wire.StoppedReason(sent,traffic);
                if(result==Result.Cleanup) return Result.RollbackCleanup;
                return result==Result.Conflict ? result : Result.RollbackFailed;
            } catch { return Result.RollbackFailed; }
        }
        Result Stop() {
            int code=Run("/uninstalltunnelservice "+Wire.Name);
            if(code==-2) return Result.TimedOut;
            for(int i=0;i<60;i++) {
                var state=Read();
                if(state==Stage.Conflict) return Result.Conflict;
                if(state==Stage.Absent) {
                    try { Cleanup(); } catch { return Result.Cleanup; }
                    return Result.Done;
                }
                if(code!=0 && state!=Stage.Stopping && state!=Stage.AdapterActive) return Result.Failed;
                Delay(250);
            }
            return Result.TimedOut;
        }
        internal Result Apply(bool start,Entry entry,string fixedPath) {
            var initial=Read();
            if (initial==Stage.Conflict) return Result.Conflict;
            if (initial==Stage.Unavailable) return Result.Missing;
            if (start) {
                if (initial!=Stage.Absent) return Result.Changed;
                if (Other()) return Result.Busy;
                try { Prepare(entry.Profile); } catch { return Result.Storage; }
            } else if (initial!=Stage.Running && initial!=Stage.Stopped) return Result.Changed;
            if (Read()!=initial) return Result.Changed;
            if (!start) return Stop();
            string args="/installtunnelservice \""+fixedPath+"\"";
            int code=Run(args);
            if (code==-2) return Result.TimedOut;
            for (int attempts=0;attempts<60;attempts++) {
                var state=Read();
                if (state==Stage.Conflict) return Result.Conflict;
                if (state==Stage.Running && code==0) return CheckStart(entry.Profile);
                if (code!=0) {
                    if (state==Stage.Absent) { try { Cleanup(); } catch {} }
                    return Result.Failed;
                }
                Delay(250);
            }
            var final=Read();
            if (final==Stage.Conflict) return Result.Conflict;
            if (final==Stage.Starting) return Result.Pending;
            if (final==Stage.Running) return CheckStart(entry.Profile);
            if (final==Stage.Absent) {
                try { Cleanup(); } catch { return Result.Storage; }
            }
            return Result.NoService;
        }
    }

    // The LocalSystem service must read the configuration after a reboot.
    // The machine-scope encrypted blob is additionally isolated by a locked ACL.
    internal sealed class ServiceFiles {
        readonly string directory;
        internal string FilePath { get { return Path.Combine(directory,Wire.Name+".conf.dpapi"); } }
        static readonly SecurityIdentifier Admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
        static readonly SecurityIdentifier SystemUser = new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
        internal ServiceFiles(string root) { directory = Path.Combine(root,"WhiteVPN.Link"); }
        static void Validate(FileSystemSecurity security) {
            var owner = security.GetOwner(typeof(SecurityIdentifier));
            if (!owner.Equals(Admin) && !owner.Equals(SystemUser)) throw new UnauthorizedAccessException();
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(SecurityIdentifier))) {
                if (rule.AccessControlType == AccessControlType.Allow &&
                    !rule.IdentityReference.Equals(Admin) && !rule.IdentityReference.Equals(SystemUser))
                    throw new UnauthorizedAccessException();
            }
        }
        void Verify() {
            LocalFiles.CheckPath(FilePath);
            Validate(Directory.GetAccessControl(directory));
            if (File.Exists(FilePath)) Validate(File.GetAccessControl(FilePath));
        }
        internal void Prepare(Config profile) {
            LocalFiles.CheckPath(directory);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.SetOwner(Admin);
            foreach (var sid in new[]{SystemUser,Admin})
                acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory,acl);
            Verify();
            byte[] data = profile.ForTunnel();
            byte[] encrypted;
            try { encrypted = Protect(data); }
            finally { Array.Clear(data,0,data.Length); }
            var fileAcl = new FileSecurity();
            fileAcl.SetAccessRuleProtection(true,false);
            fileAcl.SetOwner(Admin);
            foreach (var sid in new[]{SystemUser,Admin})
                fileAcl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,AccessControlType.Allow));
            string temp = Path.Combine(directory, Guid.NewGuid().ToString("N")+".tmp");
            bool staged=false;
            try {
                using (var stream=new FileStream(temp,FileMode.CreateNew,FileSystemRights.Write,FileShare.None,
                                               4096,FileOptions.WriteThrough,fileAcl)) {
                    staged=true;
                    stream.Write(encrypted,0,encrypted.Length);
                }
                Verify();
                if (File.Exists(FilePath)) File.Replace(temp,FilePath,null);
                else File.Move(temp,FilePath);
                staged=false;
            } finally { if(staged && File.Exists(temp)) File.Delete(temp); }
            Verify();
        }
        internal void Cleanup() {
            if (!File.Exists(FilePath)) return;
            Verify();
            File.Delete(FilePath);
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Blob { internal int Size; internal IntPtr Bytes; }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
        static extern bool CryptProtectData(ref Blob input,string description,IntPtr entropy,IntPtr reserved,
                                             IntPtr prompt,int flags,out Blob output);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr p);
        static byte[] Protect(byte[] data) {
            var pin = GCHandle.Alloc(data,GCHandleType.Pinned);
            try {
                var input = new Blob {Size=data.Length, Bytes=pin.AddrOfPinnedObject()};
                Blob result;
                // WireGuard requires the exact tunnel name as the DPAPI description.
                if (!CryptProtectData(ref input,Wire.Name,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1|4,out result))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                try {
                    byte[] copy = new byte[result.Size];
                    Marshal.Copy(result.Bytes,copy,0,copy.Length);
                    return copy;
                } finally { LocalFree(result.Bytes); }
            } finally { pin.Free(); }
        }
    }
}
