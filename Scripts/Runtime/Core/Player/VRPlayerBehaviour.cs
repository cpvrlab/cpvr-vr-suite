using System;
using Unity.Netcode;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    public class VRPlayerBehaviour : NetworkBehaviour
    {
        public static event Action<VRPlayerBehaviour> OnPlayerSpawned;
        public static event Action<VRPlayerBehaviour> OnPlayerDespawned;

        public override void OnNetworkSpawn()
        {
            if (IsServer)
                OnPlayerSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer)
                OnPlayerDespawned?.Invoke(this);
        }
    }
}
