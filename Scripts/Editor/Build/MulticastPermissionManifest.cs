using System.IO;
using System.Text;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

// LobbyDiscovery holds a WifiManager.MulticastLock while it searches, because Android may drop
// broadcast packets otherwise. Acquiring the lock needs this (normal, install-time) permission.
class MulticastPermissionManifest : IPostGenerateGradleAndroidProject
{
    const string k_AndroidNs = "http://schemas.android.com/apk/res/android";
    const string k_Permission = "android.permission.CHANGE_WIFI_MULTICAST_STATE";

    // Run after XR/OpenXR manifest hooks
    public int callbackOrder => 10000;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        // path points to unityLibrary; its manifest gets merged into the launcher
        var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        if (!File.Exists(manifestPath))
        {
            Debug.LogWarning($"[VR Suite] AndroidManifest not found at {manifestPath}, multicast permission not added.");
            return;
        }

        var doc = new XmlDocument();
        doc.Load(manifestPath);
        var manifest = doc.SelectSingleNode("/manifest");
        if (manifest == null) return;

        foreach (XmlElement permission in manifest.SelectNodes("uses-permission"))
            if (permission.GetAttribute("name", k_AndroidNs) == k_Permission) return;

        var element = doc.CreateElement("uses-permission");
        var name = doc.CreateAttribute("android", "name", k_AndroidNs);
        name.Value = k_Permission;
        element.Attributes.Append(name);
        manifest.PrependChild(element);
        using var writer = new XmlTextWriter(manifestPath, new UTF8Encoding(false)) { Formatting = Formatting.Indented };
        doc.Save(writer);
    }
}
