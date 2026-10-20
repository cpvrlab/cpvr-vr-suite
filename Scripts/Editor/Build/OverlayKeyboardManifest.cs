using System.IO;
using System.Text;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

// Quest OS only shows its system keyboard (TouchScreenKeyboard) if the manifest declares
// oculus.software.overlay_keyboard. OpenXR Meta Quest feature doesn't add it, so inject it here
// instead of relying on a custom main manifest template.
class OverlayKeyboardManifest : IPostGenerateGradleAndroidProject
{
    const string k_AndroidNs = "http://schemas.android.com/apk/res/android";
    const string k_Feature = "oculus.software.overlay_keyboard";

    // Run after XR/OpenXR manifest hooks
    public int callbackOrder => 10000;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        // path points to unityLibrary; its manifest gets merged into the launcher
        var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        if (!File.Exists(manifestPath))
        {
            Debug.LogWarning($"[VR Suite] AndroidManifest not found at {manifestPath}, overlay keyboard not enabled.");
            return;
        }

        var doc = new XmlDocument();
        doc.Load(manifestPath);
        var manifest = doc.SelectSingleNode("/manifest");
        if (manifest == null) return;

        foreach (XmlElement feature in manifest.SelectNodes("uses-feature"))
            if (feature.GetAttribute("name", k_AndroidNs) == k_Feature) return;

        var element = doc.CreateElement("uses-feature");
        element.Attributes.Append(CreateAndroidAttribute(doc, "name", k_Feature));
        element.Attributes.Append(CreateAndroidAttribute(doc, "required", "false"));
        manifest.AppendChild(element);
        using var writer = new XmlTextWriter(manifestPath, new UTF8Encoding(false)) { Formatting = Formatting.Indented };
        doc.Save(writer);
    }

    static XmlAttribute CreateAndroidAttribute(XmlDocument doc, string name, string value)
    {
        var attr = doc.CreateAttribute("android", name, k_AndroidNs);
        attr.Value = value;
        return attr;
    }
}
