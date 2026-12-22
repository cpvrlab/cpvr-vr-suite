using System.Net;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    /// <summary>A lobby heard by <see cref="LobbyDiscovery"/>. Keyed by the address the beacon came from.</summary>
    public sealed class DiscoveredLobby
    {
        public IPAddress Address { get; }
        public ushort Port { get; private set; }
        /// <summary>The host's join code; empty when the host's network is not /24.</summary>
        public string JoinCode { get; private set; }
        public int PlayerCount { get; private set; }
        public string AppVersion { get; private set; }
        /// <summary>Same app version as this build. Other lobbies are listed but never joined.</summary>
        public bool IsCompatible => AppVersion == Application.version;
        /// <summary>Time.realtimeSinceStartup of the last beacon.</summary>
        public float LastHeard { get; private set; }

        /// <summary>"Lobby 42", or the address when the host has no join code.</summary>
        public string DisplayName => string.IsNullOrEmpty(JoinCode) ? Address.ToString() : "Lobby " + JoinCode;

        internal DiscoveredLobby(IPAddress address) => Address = address;

        /// <summary>Takes the beacon's values. True when anything shown in the list changed.</summary>
        internal bool Update(LobbyBeacon beacon, float now)
        {
            LastHeard = now;
            var changed = Port != beacon.port || JoinCode != (beacon.code ?? string.Empty) ||
                          PlayerCount != beacon.players || AppVersion != beacon.app;
            Port = (ushort)beacon.port;
            JoinCode = beacon.code ?? string.Empty;
            PlayerCount = beacon.players;
            AppVersion = beacon.app;
            return changed;
        }
    }
}
