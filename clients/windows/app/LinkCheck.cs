using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Wavernix {
    // Only during an explicit full-tunnel start, never in Inspect or Diagnose.
    internal static class StartupPacket {
        internal static bool TrySend(Config profile,Func<bool> owns) {
            var adapter=NetworkInterface.GetAllNetworkInterfaces().SingleOrDefault(a=>
                String.Equals(a.Name,Wire.Name,StringComparison.OrdinalIgnoreCase));
            if(adapter==null || adapter.OperationalStatus!=OperationalStatus.Up ||
                !adapter.Description.StartsWith("WireGuard",StringComparison.OrdinalIgnoreCase)) return false;
            var properties=adapter.GetIPProperties();
            foreach(var local in properties.UnicastAddresses) {
                if(local.DuplicateAddressDetectionState!=DuplicateAddressDetectionState.Preferred) continue;
                var source=local.Address;
                if(!profile.StartupSource(source)) continue;
                bool v4=source.AddressFamily==AddressFamily.InterNetwork;
                int index=v4 ? properties.GetIPv4Properties().Index : properties.GetIPv6Properties().Index;
                if(Attempt(profile,source,index,owns,LinkCheck.Through,Send)) return true;
            }
            return false;
        }
        internal static bool Attempt(Config profile,IPAddress source,int index,Func<bool> owns,
            Func<IPAddress,int,bool?> through,Func<IPAddress,IPAddress,int,bool> send) {
            if(index<=0 || !profile.StartupSource(source)) return false;
            // Documentation prefixes, never the user's DNS or a public test service.
            var target=IPAddress.Parse(source.AddressFamily==AddressFamily.InterNetwork ? "203.0.113.1" : "2001:db8::1");
            if(source.Equals(target) || through(target,index)!=true || !owns()) return false;
            return send(source,target,index);
        }
        static bool Send(IPAddress source,IPAddress target,int index) {
            bool v4=source.AddressFamily==AddressFamily.InterNetwork;
            using(var socket=new Socket(source.AddressFamily,SocketType.Dgram,ProtocolType.Udp)) {
                if(!v4) socket.DualMode=false;
                var level=v4 ? SocketOptionLevel.IP : SocketOptionLevel.IPv6;
                // Winsock IP_UNICAST_IF / IPV6_UNICAST_IF and TTL / unicast hops.
                // Never fall back to a socket without the interface and source pinned.
                socket.SetSocketOption(level,(SocketOptionName)31,v4 ? IPAddress.HostToNetworkOrder(index) : index);
                socket.SetSocketOption(level,(SocketOptionName)4,1);
                socket.Bind(new IPEndPoint(source,0));
                socket.SendTimeout=500;
                if(LinkCheck.Through(target,index)!=true) return false;
                return socket.SendTo(new byte[1],new IPEndPoint(target,9))==1;
            }
        }
    }

    // On-demand diagnostics only. No name lookups, sockets, requests or profile reads.
    internal sealed class LinkCheck {
        internal readonly Result Reply;
        internal string Network="";
        internal LinkCheck(Result reply) { Reply=reply; }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint GetBestInterfaceEx(byte[] address,out uint index);

        internal static byte[] AddressBytes(IPAddress ip) {
            var address=new IPEndPoint(ip,0).Serialize();
            var bytes=new byte[address.Size];
            for(int i=0;i<bytes.Length;i++) bytes[i]=address[i];
            return bytes;
        }

        internal static bool? Through(IPAddress ip,int index) {
            uint best;
            if (GetBestInterfaceEx(AddressBytes(ip),out best)!=0) return null;
            return index>0 && best==index;
        }
        static string Route(bool? usesVpn) {
            return !usesVpn.HasValue ? Lang.T("LinkCheck0") : usesVpn.Value ? Lang.T("LinkCheck1") : Lang.T("LinkCheck2");
        }
        internal static string Summary(bool? v4,bool? v6,int mtu,bool?[] dns) {
            var info=Lang.T("LinkCheck3")+Route(v4)+"   ·   IPv6 — "+Route(v6);
            if(mtu>0) info+="\nMTU IPv4 — "+mtu;
            if(dns.Length==0) info+=Lang.T("LinkCheck4");
            else if(dns.Any(d=>d==false)) info+=Lang.T("LinkCheck5");
            else if(dns.Any(d=>!d.HasValue)) info+=Lang.T("LinkCheck6");
            else info+=Lang.T("LinkCheck7");
            return info;
        }
        internal static string Activity(long rx,long tx,long errors,double seconds) {
            if(rx<0 || tx<0 || errors<0 || seconds<0.25 || seconds>5 || Double.IsNaN(seconds)) return "";
            return "\n\n"+Lang.T("Adapter")+" ("+seconds.ToString("F1")+(Lang.Code=="ru"?" с)":" s)")+"\n"+
                Lang.T("Receive")+" "+(rx*8e-6/seconds).ToString("F2")+" "+Lang.T("Rate")+"  ·  "+
                Lang.T("Send")+" "+(tx*8e-6/seconds).ToString("F2")+" "+Lang.T("Rate")+"\n"+
                Lang.T("Errors")+" — "+errors+"\n"+Lang.T("NotSpeed");
        }
        static long Errors(IPInterfaceStatistics stats) {
            return stats.IncomingPacketsDiscarded+stats.IncomingPacketsWithErrors+
                stats.OutgoingPacketsDiscarded+stats.OutgoingPacketsWithErrors;
        }
        internal void ReadAdapter() {
            try {
                var adapter=NetworkInterface.GetAllNetworkInterfaces().SingleOrDefault(a=>
                    String.Equals(a.Name,Wire.Name,StringComparison.OrdinalIgnoreCase));
                if(adapter==null || adapter.OperationalStatus!=OperationalStatus.Up) {
                    Network=Lang.T("LinkCheck8");
                    return;
                }
                var properties=adapter.GetIPProperties();
                var v4=adapter.Supports(NetworkInterfaceComponent.IPv4) ? properties.GetIPv4Properties() : null;
                var v6=adapter.Supports(NetworkInterfaceComponent.IPv6) ? properties.GetIPv6Properties() : null;
                int index4=v4==null ? -1 : v4.Index, index6=v6==null ? -1 : v6.Index;
                // Documentation prefixes serve as local route lookup inputs only.
                Network=Summary(Through(IPAddress.Parse("203.0.113.1"),index4),
                    Through(IPAddress.Parse("2001:db8::1"),index6),v4==null ? 0 : v4.Mtu,
                    properties.DnsAddresses.Select(ip=>Through(ip,ip.AddressFamily==AddressFamily.InterNetwork ?
                        index4 : index6)).ToArray());
                // Runs on the existing diagnostics worker, never on a background timer.
                try {
                    var first=adapter.GetIPStatistics();
                    long rx=first.BytesReceived,tx=first.BytesSent,errors=Errors(first);
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    System.Threading.Thread.Sleep(1200);
                    var last=adapter.GetIPStatistics();
                    Network+=Activity(last.BytesReceived-rx,last.BytesSent-tx,Errors(last)-errors,clock.Elapsed.TotalSeconds);
                } catch { /* Routes are still available when statistics are unsupported. */ }
            } catch { Network=Lang.T("LinkCheck9"); }
        }
        internal string Report {
            get {
                string report=Wire.Explain(Reply);
                if(Network.Length!=0) report+="\n\n"+Network;
                if(Reply==Result.Recent)
                    report+=Lang.T("LinkCheck10");
                if(Reply==Result.NoReply)
                    report+=Lang.T("LinkCheck11");
                return report+Lang.T("LinkCheck12");
            }
        }
    }
}
