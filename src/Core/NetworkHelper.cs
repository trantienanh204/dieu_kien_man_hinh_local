using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NexLink.Core
{
    public class NetAddressOption
    {
        public string Name { get; set; }
        public string Ip { get; set; }
        public string Kind { get; set; }
    }

    public static class NetworkHelper
    {
        public static List<NetAddressOption> GetLanAddresses()
        {
            List<NetAddressOption> result = new List<NetAddressOption>();
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    string desc = (nic.Description ?? "").ToLowerInvariant();
                    string name = nic.Name ?? "";
                    if (desc.Contains("virtual") && !desc.Contains("wi-fi") && !desc.Contains("direct"))
                    {
                        // Deprioritize or label virtual adapters
                    }

                    IPInterfaceProperties props = nic.GetIPProperties();
                    UnicastIPAddressInformationCollection addrs = props.UnicastAddresses;
                    for (int j = 0; j < addrs.Count; j++)
                    {
                        IPAddress ip = addrs[j].Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ipStr = ip.ToString();
                        if (ipStr.StartsWith("169.254.") || ipStr == "127.0.0.1") continue;

                        string kind = "LAN";
                        if (desc.Contains("tailscale") || name.IndexOf("tailscale", StringComparison.OrdinalIgnoreCase) >= 0 || ipStr.StartsWith("100.")) kind = "Tailscale";
                        else if (desc.Contains("radmin") || name.IndexOf("radmin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 desc.Contains("zerotier") || name.IndexOf("zerotier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 desc.Contains("wireguard") || name.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0) kind = "VPN";
                        else if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) kind = "Wi-Fi";
                        else if (desc.Contains("vmware") || desc.Contains("vbox") || desc.Contains("hyper-v") || desc.Contains("wsl")) kind = "Virtual";

                        result.Add(new NetAddressOption
                        {
                            Name = name,
                            Ip = ipStr,
                            Kind = kind
                        });
                    }
                }
            }
            catch { }

            result.Sort(delegate(NetAddressOption a, NetAddressOption b)
            {
                int scoreA = ScoreKind(a);
                int scoreB = ScoreKind(b);
                return scoreB.CompareTo(scoreA);
            });

            if (result.Count == 0)
            {
                result.Add(new NetAddressOption { Name = "Localhost", Ip = "127.0.0.1", Kind = "Local" });
            }
            return result;
        }

        private static int ScoreKind(NetAddressOption opt)
        {
            int score = 0;
            if (opt.Kind == "Wi-Fi") score += 100;
            else if (opt.Kind == "Tailscale") score += 85;
            else if (opt.Kind == "VPN") score += 84;
            else if (opt.Kind == "LAN") score += 70;
            else if (opt.Kind == "Virtual") score += 10;

            if (opt.Ip.StartsWith("192.168.")) score += 20;
            else if (opt.Ip.StartsWith("10.")) score += 15;
            else if (opt.Ip.StartsWith("172.")) score += 5;
            return score;
        }

        /// <summary>
        /// Returns active Wi-Fi default gateway IPs (e.g. phone IP when phone is Mobile Hotspot).
        /// </summary>
        public static List<string> GetWifiGateways()
        {
            List<string> gateways = new List<string>();
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props == null || props.GatewayAddresses == null) continue;
                    for (int g = 0; g < props.GatewayAddresses.Count; g++)
                    {
                        IPAddress gw = props.GatewayAddresses[g].Address;
                        if (gw == null || gw.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ipStr = gw.ToString();
                        if (ipStr != "0.0.0.0" && !IsCommonHomeRouterIp(ipStr) && !gateways.Contains(ipStr))
                        {
                            gateways.Add(ipStr);
                        }
                    }
                }
            }
            catch { }
            return gateways;
        }

        public static bool IsCommonHomeRouterIp(string ip)
        {
            return ip == "192.168.1.1" || ip == "192.168.0.1";
        }
    }
}
