using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace Wavernix {
    // Only messages created by the client are suitable for display.
    internal class Problem : Exception {
        public Problem(string message) : base(message) {}
    }

    internal sealed class Config {
        internal const int Limit = 65536;
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly string[] InterfaceKeys = {"PrivateKey", "Address", "DNS", "ListenPort", "MTU"};
        static readonly string[] PeerKeys = {"PublicKey", "Endpoint", "AllowedIPs", "PresharedKey", "PersistentKeepalive"};
        static readonly string[] Required = {"PrivateKey", "Address", "PublicKey", "Endpoint", "AllowedIPs"};
        readonly Dictionary<string,string> values;
        Config(Dictionary<string,string> fields) { values = fields; }

        internal bool MatchesPeer(string key) { return String.Equals(values["PublicKey"],key,StringComparison.Ordinal); }
        internal string Endpoint { get { return values["Endpoint"]; } }
        internal string Routes { get { return values["AllowedIPs"]; } }
        internal string Dns { get { return values.ContainsKey("DNS") ? values["DNS"] : Lang.T("Profiles0"); } }
        // Classify routes without changing them. A pair of complementary /1s
        // also carries all traffic of the corresponding address family.
        static bool Covers(string[] routes,bool ipv6) {
            var halves=0;
            foreach(string route in routes) {
                if(route.Contains(":")!=ipv6) continue;
                var parts=route.Split('/');
                int length=Int32.Parse(parts[1],CultureInfo.InvariantCulture);
                if(length==0) return true;
                if(length==1) halves|=IPAddress.Parse(parts[0]).GetAddressBytes()[0]<128 ? 1 : 2;
            }
            return halves==3;
        }
        bool full4,full6;
        internal bool DefaultRoute { get { return full4 || full6; } }
        internal bool StartupSource(IPAddress ip) {
            if(ip==null || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
            if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6) {
                if(!full6 || ip.IsIPv6Multicast || ip.IsIPv6LinkLocal || ip.IsIPv4MappedToIPv6 || ip.ScopeId!=0) return false;
            } else {
                var bytes=ip.GetAddressBytes();
                if(!full4 || bytes[0]==0 || bytes[0]>=224 || (bytes[0]==169 && bytes[1]==254)) return false;
            }
            return values["Address"].Split(',').Any(cidr=>IPAddress.Parse(cidr.Trim().Split('/')[0]).Equals(ip));
        }
        static bool ContainsIp(byte[] network,int bits,byte[] address) {
            if(address.Length!=network.Length) return false;
            for(int i=0;bits>0;i++,bits-=8) {
                int shift=Math.Max(0,8-bits);
                if((address[i]>>shift)!=(network[i]>>shift)) return false;
            }
            return true;
        }
        string dnsIssue;
        bool missingFamily;
        internal string DnsWarning { get {return dnsIssue==null ? null : Lang.T(dnsIssue);} }
        internal string Warnings {
            get {
                var notes=new List<string>();
                if(dnsIssue!=null) notes.Add(DnsWarning);
                if(!full4 || !full6) notes.Add(Lang.T("Profiles3"));
                if(missingFamily) notes.Add(Lang.T("Family"));
                return String.Join(" ",notes);
            }
        }
        void CheckRoutes() {
            var routes = Routes.Split(',').Select(s => s.Trim()).ToArray();

            if (!values.ContainsKey("DNS")) dnsIssue="Profiles1";
            else {
                var addresses=values["Address"].Split(',');
                bool has4=addresses.Any(a=>!a.Contains(":")),has6=addresses.Any(a=>a.Contains(":"));
                var servers=values["DNS"].Split(',').Select(v=>IPAddress.Parse(v.Trim()).GetAddressBytes())
                    .Where(ip=>ip.Length==16 ? has6 : has4).ToArray();
                bool routed=servers.All(ip=>routes.Any(route=>{
                    var parts=route.Split('/');
                    var net=IPAddress.Parse(parts[0]).GetAddressBytes();
                    int bits=Int32.Parse(parts[1],CultureInfo.InvariantCulture);
                    return ContainsIp(net,bits,ip);
                }));
                if(servers.Length==0) dnsIssue="Profiles2";
                else if(!routed || servers.Length!=values["DNS"].Split(',').Length) dnsIssue="DnsPartial";
            }

            full4=Covers(routes,false);
            full6=Covers(routes,true);
            missingFamily=full4 && !values["Address"].Split(',').Any(a=>!a.Contains(":")) ||
                full6 && !values["Address"].Contains(":");
        }

        static bool Secret(string key) { return key.EndsWith("Key", StringComparison.Ordinal); }
        internal static bool IsKey(string s) {
            if (s.Length != 44 || !Regex.IsMatch(s, @"\A[A-Za-z0-9+/]{43}=\z")) return false;
            byte[] data = null;
            try {
                data = Convert.FromBase64String(s);
                return data.Length == 32 && data.Any(b => b != 0) && Convert.ToBase64String(data) == s;
            } catch (FormatException) { return false; }
            finally { if (data != null) Array.Clear(data,0,data.Length); }
        }
        static bool Number(string s,int min,int max) {
            int n;
            return s.Length <= 5 && Int32.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n)
                   && n >= min && n <= max;
        }
        static bool Ip(string s) {
            IPAddress ip;
            if (s.Contains(":")) return s.Length <= 45 && Regex.IsMatch(s,@"\A[0-9a-fA-F:.]+\z")
                && IPAddress.TryParse(s, out ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
            var parts = s.Split('.');
            return parts.Length == 4 && parts.All(p => Number(p,0,255) && (p.Length == 1 || p[0] != '0'));
        }
        static bool Cidr(string s) {
            var p = s.Split('/');
            return p.Length == 2 && Ip(p[0]) && Number(p[1],0,p[0].Contains(":") ? 128 : 32);
        }
        internal static bool Server(string s) {
            int i = s.LastIndexOf(':');
            if (i <= 0 || !Number(s.Substring(i+1),1,65535)) return false;
            var host = s.Substring(0,i);
            if (host.StartsWith("[") && host.EndsWith("]") && host.Contains(":")) return Ip(host.Substring(1,host.Length-2));
            if (Regex.IsMatch(host,@"\A[0-9.]+\z")) return Ip(host);
            return host.Length <= 253 && host.Split('.').All(p =>
                Regex.IsMatch(p,@"\A[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z"));
        }
        static bool Field(string key,string value,Func<string,bool> validKey) {
            switch(key) {
                case "Address": case "AllowedIPs": return value.Split(',').All(v => Cidr(v.Trim()));
                case "DNS": return value.Split(',').Length<=16 && value.Split(',').All(v => Ip(v.Trim()));
                case "ListenPort": case "PersistentKeepalive": return Number(value,0,65535);
                case "MTU": return Number(value,576,65535);
                case "Endpoint": return Server(value);
                default: return Secret(key) && validKey(value);
            }
        }

        internal static Config Parse(string text) { return Read(text,null,IsKey); }
        internal Config Edit(string text) { return Read(text,this,IsKey); }
#if OFFLINE_TESTS
        // The shipping binary has neither test symbols nor a test-key exception.
        internal static Config Fixture(string text, Config source) {
            return Read(text,source,v => v == "TEST_ONLY");
        }
#endif
        static Config Read(string text, Config prior, Func<string,bool> validateKey) {
            if (text == null || Utf8.GetByteCount(text) > Limit) throw new Problem(Lang.T("Profiles4"));
            var fields = new Dictionary<string,string>(StringComparer.Ordinal);
            if (prior != null) foreach (var kv in prior.values) if (Secret(kv.Key)) fields.Add(kv.Key,kv.Value);
            int section = 0, number = 0;
            foreach (var raw in text.TrimStart('\ufeff').Split('\n')) {
                number++;
                var s = raw.Split('#')[0].TrimEnd('\r');
                string prefix = Lang.T("Profiles5") + number + ". ";
                if (s.Any(c => (c < 32 && c != '\t') || c > 126)) throw new Problem(prefix+Lang.T("Profiles6"));
                s = s.Trim();
                if (s.Length == 0) continue;
                if (s == "[Interface]" && section == 0) { section++; continue; }
                if (s == "[Peer]" && section == 1) { section++; continue; }
                int sep = s.IndexOf('=');
                if (section == 0 || sep <= 0) throw new Problem(prefix+Lang.T("Profiles7"));
                string k = s.Substring(0,sep).Trim(), v = s.Substring(sep+1).Trim();
                k = (section == 1 ? InterfaceKeys : PeerKeys).FirstOrDefault(name => String.Equals(name,k,StringComparison.OrdinalIgnoreCase));
                if (k == null)
                    throw new Problem(prefix+Lang.T("Profiles8"));
                if (prior != null && Secret(k)) throw new Problem(prefix+Lang.T("Profiles9"));
                if (fields.ContainsKey(k)) throw new Problem(prefix+Lang.T("Profiles10")+k+Lang.T("Profiles11"));
                if (!Field(k,v,validateKey)) throw new Problem(prefix+Lang.T("Profiles12")+k+".");
                fields.Add(k,v);
            }
            foreach (var k in Required) if (!fields.ContainsKey(k)) throw new Problem(Lang.T("Profiles13")+k+".");
            if(fields["PrivateKey"]==fields["PublicKey"] && fields["PrivateKey"].Length==44)
                throw new Problem(Lang.T("NameMatch"));
            var result = new Config(fields);
            result.CheckRoutes();
            if (Utf8.GetByteCount(result.Serialize(true)) > Limit) throw new Problem(Lang.T("Profiles14"));
            return result;
        }

        string Serialize(bool includeKeys) {
            var text = new StringBuilder();
            foreach (var group in new[]{InterfaceKeys,PeerKeys}) {
                text.Append(group == InterfaceKeys ? "[Interface]\r\n" : "\r\n[Peer]\r\n");
                foreach (var key in group)
                    if ((includeKeys || !Secret(key)) && values.ContainsKey(key))
                        text.Append(key).Append(" = ").Append(values[key]).Append("\r\n");
            }
            return text.ToString();
        }
        internal string Visible { get { return Serialize(false); } }
        internal byte[] ForTunnel() { return Utf8.GetBytes(Serialize(true)); }
    }

    internal class Entry {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly Config Profile;
        internal Entry(string id,string name,Config profile) {
            if (!ValidId(id)) throw new Problem(Lang.T("Profiles15"));
            if (!Regex.IsMatch(name,@"\A[\p{L}\p{N}][\p{L}\p{N} ._()\-]{0,39}\z"))
                throw new Problem(Lang.T("Profiles16"));
            Id = id; Name = name; Profile = profile;
        }
        internal static bool ValidId(string id) { return id != null && Regex.IsMatch(id,@"\A[a-f0-9]{32}\z"); }
        public override string ToString() { return Name; }
    }

    internal static class LocalFiles {
        internal static void CheckPath(string path) {
            if (String.IsNullOrEmpty(path) || !Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:]+\z") ||
                new DriveInfo(path.Substring(0,1)).DriveType != DriveType.Fixed)
                throw new Problem(Lang.T("Profiles17"));
            for (var dir = Directory.GetParent(path); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new Problem(Lang.T("Profiles18"));
            if ((File.Exists(path) || Directory.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new Problem(Lang.T("Profiles19"));
        }
        internal static byte[] Read(string path, int limit) {
            CheckPath(path);
            using (var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if (stream.Length > limit) throw new Problem(Lang.T("Profiles20"));
                int length=(int)stream.Length;
                byte[] result=new BinaryReader(stream).ReadBytes(length);
                if(result.Length!=length) { Array.Clear(result,0,result.Length); throw new EndOfStreamException(); }
                return result;
            }
        }
        internal static Config Import(string path) {
            if (!String.Equals(Path.GetExtension(path),".conf",StringComparison.OrdinalIgnoreCase))
                throw new Problem(Lang.T("Profiles21"));
            var data = Read(path,Config.Limit);
            try { return Config.Parse(Config.Utf8.GetString(data)); }
            catch (DecoderFallbackException) { throw new Problem(Lang.T("Profiles22")); }
            finally { Array.Clear(data,0,data.Length); }
        }
    }

    internal interface IProfiles {
        List<Entry> Load(out int skipped);
        Entry Get(string id);
        void Save(Entry item);
        void Remove(string id);
        int ThemeId { get; set; }
        bool NewYear { get; set; }
        string Language {get;set;}
    }

    // Only the encrypted payload and a random identifier are persisted. The label
    // and the endpoint are inside the DPAPI envelope, never part of a filename.
    internal sealed class Vault : IProfiles {
        readonly string dir;
        internal Vault(string root) { dir = Path.Combine(root,"WhiteVPN.data"); }
        string Location(string id) {
            if (!Entry.ValidId(id)) throw new Problem(Lang.T("Profiles23"));
            return Path.Combine(dir,id+".wvp");
        }
        void Write(string path,byte[] encrypted) {
            LocalFiles.CheckPath(path);
            Directory.CreateDirectory(dir);
            LocalFiles.CheckPath(path);
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl,AccessControlType.Allow));
            string temp = Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            bool staged=false;
            try {
                using (var f=new FileStream(temp,FileMode.CreateNew,FileSystemRights.Write,FileShare.None,4096,FileOptions.WriteThrough,acl)) {
                    staged=true;
                    f.Write(encrypted,0,encrypted.Length);
                }
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
                staged=false;
            } finally { if(staged && File.Exists(temp)) File.Delete(temp); }
        }
        public void Save(Entry item) {
            byte[] blob = item.Profile.ForTunnel();
            byte[] label = Config.Utf8.GetBytes(item.Name+"\n");
            byte[] plain = new byte[blob.Length+label.Length];
            try {
                Buffer.BlockCopy(label,0,plain,0,label.Length);
                Buffer.BlockCopy(blob,0,plain,label.Length,blob.Length);
                Write(Location(item.Id),ProtectedData.Protect(plain,Config.Utf8.GetBytes(item.Id),DataProtectionScope.CurrentUser));
            } finally { Array.Clear(blob,0,blob.Length); Array.Clear(plain,0,plain.Length); }
        }
        public Entry Get(string id) {
            byte[] plain = ProtectedData.Unprotect(LocalFiles.Read(Location(id),131072),
                Config.Utf8.GetBytes(id),DataProtectionScope.CurrentUser);
            try {
                var text = Config.Utf8.GetString(plain);
                int i = text.IndexOf('\n');
                if (i < 1) throw new Problem(Lang.T("Profiles24"));
                return new Entry(id,text.Substring(0,i),Config.Parse(text.Substring(i+1)));
            } finally { Array.Clear(plain,0,plain.Length); }
        }
        public List<Entry> Load(out int skipped) {
            skipped = 0;
            var entries = new List<Entry>();
            if (!Directory.Exists(dir)) return entries;
            LocalFiles.CheckPath(dir);
            foreach (var file in Directory.EnumerateFiles(dir,"*.wvp").Take(256)) {
                try { entries.Add(Get(Path.GetFileNameWithoutExtension(file))); }
                catch { skipped++; }
            }
            return entries.OrderBy(item=>item.Name).ToList();
        }
        public void Remove(string id) {
            var path = Location(id);
            LocalFiles.CheckPath(path);
            File.Delete(path);
        }
        public string Language {
            get {
                var path=Path.Combine(dir,"language");
                return File.Exists(path) ? Encoding.ASCII.GetString(LocalFiles.Read(path,2)) : null;
            }
            set {
                if(value!="ru" && value!="en") throw new ArgumentException();
                Write(Path.Combine(dir,"language"),Encoding.ASCII.GetBytes(value));
            }
        }
        public int ThemeId {
            get {
                var path = Path.Combine(dir,"theme");
                if (!File.Exists(path)) return 1;
                byte[] setting=LocalFiles.Read(path,16);
                return setting.Length==1 ? Skin.FromId(setting[0]).Id : 1;
            }
            set { Write(Path.Combine(dir,"theme"),new byte[]{(byte)value}); }
        }
        // Independent, non-secret appearance flag. Preserve the existing theme file.
        public bool NewYear {
            get {
                var path=Path.Combine(dir,"winter");
                if (!File.Exists(path)) return true;
                var flag=LocalFiles.Read(path,1);
                return flag.Length==1 && flag[0]==1;
            }
            set { Write(Path.Combine(dir,"winter"),new byte[]{value?(byte)1:(byte)0}); }
        }
    }
}
