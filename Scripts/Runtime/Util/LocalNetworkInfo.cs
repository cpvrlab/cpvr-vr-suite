using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Util
{
    /// <summary>
    /// The device's IPv4 address on the local network and the size of that network.
    /// On the Quest it comes from Android's ConnectivityManager, elsewhere from the network
    /// interfaces, with a DNS lookup of the own host name as the last resort.
    /// </summary>
    public readonly struct LocalNetworkInfo
    {
        /// <summary>The IPv4 address, or null when the device has none.</summary>
        public IPAddress Address { get; }

        /// <summary>Network prefix length (24 for 255.255.255.0), or -1 when unknown.</summary>
        public int PrefixLength { get; }

        /// <summary>Directed broadcast address of the network, or null when the prefix is unknown.</summary>
        public IPAddress BroadcastAddress { get; }

        public bool IsValid => Address != null;
        public bool IsSlash24 => IsValid && PrefixLength == 24;
        public int LastOctet => IsValid ? Address.GetAddressBytes()[3] : -1;

        public LocalNetworkInfo(IPAddress address, int prefixLength)
        {
            Address = address;
            PrefixLength = address != null && prefixLength > 0 && prefixLength <= 32 ? prefixLength : -1;
            BroadcastAddress = Address != null && PrefixLength > 0 ? GetBroadcast(Address, PrefixLength) : null;
        }

        /// <summary>"/22", or "of unknown size" when the prefix is unknown.</summary>
        public string PrefixDescription => PrefixLength > 0 ? "/" + PrefixLength : "of unknown size";

        public override string ToString() =>
            IsValid ? $"{Address}/{(PrefixLength > 0 ? PrefixLength.ToString() : "?")}" : "no network";

        /// <summary>
        /// The address with the same first three octets as this device and the given last octet.
        /// Only valid on /24 networks.
        /// </summary>
        public bool TryGetSlash24Address(int lastOctet, out IPAddress address)
        {
            address = null;
            if (!IsSlash24 || lastOctet < 1 || lastOctet > 254) return false;
            var bytes = Address.GetAddressBytes();
            bytes[3] = (byte)lastOctet;
            address = new IPAddress(bytes);
            return true;
        }

        /// <summary>Reads the current network. Never throws; returns an invalid info without network.</summary>
        public static LocalNetworkInfo Get()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (TryGetFromAndroid(out var androidInfo))
                    return androidInfo;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LocalNetworkInfo] Android lookup failed: {e.Message}");
            }
#endif
            try
            {
                if (TryGetFromInterfaces(out var interfaceInfo))
                    return interfaceInfo;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LocalNetworkInfo] Interface lookup failed: {e.Message}");
            }

            try
            {
                return GetFromDns();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LocalNetworkInfo] DNS lookup failed: {e.Message}");
                return default;
            }
        }

        static IPAddress GetBroadcast(IPAddress address, int prefixLength)
        {
            var bytes = address.GetAddressBytes();
            uint value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
            uint hostMask = prefixLength >= 32 ? 0u : uint.MaxValue >> prefixLength;
            value |= hostMask;
            return new IPAddress(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
        }

        static int PrefixFromMask(IPAddress mask)
        {
            if (mask == null) return -1;
            var bytes = mask.GetAddressBytes();
            if (bytes.Length != 4) return -1;
            uint value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
            int prefix = 0;
            while (prefix < 32 && (value & 0x80000000u) != 0)
            {
                prefix++;
                value <<= 1;
            }
            // A valid mask has no ones after the first zero
            return value == 0 && prefix > 0 ? prefix : -1;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // ConnectivityManager -> active Network -> LinkProperties -> LinkAddress (address + prefix length)
        static bool TryGetFromAndroid(out LocalNetworkInfo info)
        {
            info = default;
            using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
            if (activity == null) return false;
            using var connectivity = activity.Call<AndroidJavaObject>("getSystemService", "connectivity");
            if (connectivity == null) return false;
            using var network = connectivity.Call<AndroidJavaObject>("getActiveNetwork");
            if (network == null) return false;
            using var linkProperties = connectivity.Call<AndroidJavaObject>("getLinkProperties", network);
            if (linkProperties == null) return false;
            using var linkAddresses = linkProperties.Call<AndroidJavaObject>("getLinkAddresses");
            var count = linkAddresses.Call<int>("size");
            for (var i = 0; i < count; i++)
            {
                using var linkAddress = linkAddresses.Call<AndroidJavaObject>("get", i);
                using var inetAddress = linkAddress.Call<AndroidJavaObject>("getAddress");
                var host = inetAddress.Call<string>("getHostAddress");
                if (!IPAddress.TryParse(host, out var address) ||
                    address.AddressFamily != AddressFamily.InterNetwork ||
                    IPAddress.IsLoopback(address))
                    continue;

                info = new LocalNetworkInfo(address, linkAddress.Call<int>("getPrefixLength"));
                return true;
            }
            return false;
        }
#endif

        // Picks the IPv4 address of the most likely LAN interface: up, not loopback or virtual,
        // preferably with a gateway, Wi-Fi before Ethernet.
        static bool TryGetFromInterfaces(out LocalNetworkInfo info)
        {
            info = default;
            var bestScore = int.MinValue;

            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up) continue;
                var type = networkInterface.NetworkInterfaceType;
                if (type == NetworkInterfaceType.Loopback || type == NetworkInterfaceType.Tunnel) continue;
                if (IsVirtual(networkInterface)) continue;

                IPInterfaceProperties properties;
                try { properties = networkInterface.GetIPProperties(); }
                catch (Exception) { continue; }

                var hasGateway = false;
                try
                {
                    foreach (var gateway in properties.GatewayAddresses)
                        if (gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !gateway.Address.Equals(IPAddress.Any))
                            hasGateway = true;
                }
                catch (Exception)
                {
                    // Not supported on every platform
                }

                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) continue;
                    // 169.254.x.x: no DHCP answer, not a usable network
                    if (address.GetAddressBytes()[0] == 169 && address.GetAddressBytes()[1] == 254) continue;

                    var score = (hasGateway ? 10 : 0) +
                                (type == NetworkInterfaceType.Wireless80211 ? 2 :
                                 type == NetworkInterfaceType.Ethernet ? 1 : 0);
                    if (score <= bestScore) continue;

                    bestScore = score;
                    info = new LocalNetworkInfo(address, GetPrefixLength(unicast));
                }
            }

            return info.IsValid;
        }

        static int GetPrefixLength(UnicastIPAddressInformation unicast)
        {
            try
            {
                var prefix = PrefixFromMask(unicast.IPv4Mask);
                if (prefix > 0) return prefix;
            }
            catch (Exception)
            {
                // Not implemented on every platform
            }

            try
            {
                return unicast.PrefixLength;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        static bool IsVirtual(NetworkInterface networkInterface)
        {
            var text = (networkInterface.Name + " " + networkInterface.Description).ToLowerInvariant();
            string[] markers = { "docker", "veth", "virtual", "vmware", "vbox", "hyper-v", "vethernet", "wsl", "br-", "virbr", "tailscale", "zerotier", "utun", "tap", "tun" };
            foreach (var marker in markers)
                if (text.Contains(marker))
                    return true;
            return false;
        }

        // The previous method: resolve the own host name. Gives no prefix length.
        static LocalNetworkInfo GetFromDns()
        {
            foreach (var address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    return new LocalNetworkInfo(address, -1);
            return default;
        }
    }
}
