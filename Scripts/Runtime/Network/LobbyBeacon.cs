using System;
using System.Text;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    /// <summary>
    /// The datagram a host broadcasts to announce its lobby. UTF-8 JSON, at most 256 bytes.
    /// </summary>
    [Serializable]
    public class LobbyBeacon
    {
        public const string Magic = "AVR-LOBBY";
        public const int ProtocolVersion = 1;
        public const int MaxSize = 256;

        public string magic = Magic;
        public int proto = ProtocolVersion;
        /// <summary>Application.version of the host.</summary>
        public string app;
        /// <summary>Game port the host listens on.</summary>
        public int port;
        /// <summary>Join code (the host's last octet) on /24 networks, empty otherwise.</summary>
        public string code;
        public int players;

        public byte[] Encode() => Encoding.UTF8.GetBytes(JsonUtility.ToJson(this));

        /// <summary>Parses a datagram. False for anything that is not a beacon of this protocol version.</summary>
        public static bool TryDecode(byte[] data, int length, out LobbyBeacon beacon)
        {
            beacon = null;
            if (data == null || length <= 0 || length > MaxSize) return false;

            try
            {
                var json = Encoding.UTF8.GetString(data, 0, length);
                if (!json.Contains(Magic)) return false;
                var parsed = JsonUtility.FromJson<LobbyBeacon>(json);
                if (parsed == null || parsed.magic != Magic || parsed.proto != ProtocolVersion) return false;
                if (parsed.port <= 0 || parsed.port > ushort.MaxValue) return false;
                beacon = parsed;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
