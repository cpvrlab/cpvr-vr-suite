using System;

namespace cpvr_vr_suite.Scripts.Runtime.Util
{
    /// <summary>
    /// Network helper methods.
    /// </summary>
    public static class NetworkUtil {
        /// <summary>
        /// Get the local ip address of the machine.
        /// </summary>
        /// <returns>The current IP address as a string or '?'</returns>
        [Obsolete("Use LocalNetworkInfo.Get(), which also gives the network's prefix length.")]
        public static string GetLocalIpAddress()
        {
            var info = LocalNetworkInfo.Get();
            return info.IsValid ? info.Address.ToString() : "?";
        }
    }
}
