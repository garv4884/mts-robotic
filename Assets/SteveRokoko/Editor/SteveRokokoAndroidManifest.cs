// Android (Quest) builds: the permissions RokokoLiveReceiver needs to receive the Rokoko Studio stream well over Wi-Fi.
//   INTERNET                     sockets (Unity adds it too: Player Settings > Internet Access = Require)
//   WAKE_LOCK                    the low-latency Wi-Fi lock (otherwise Wi-Fi power saving delivers packets in bursts)
//   CHANGE_WIFI_MULTICAST_STATE  the multicast lock (a stream sent to the network's broadcast address)
// All are install-time permissions: no prompt on the headset.

using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace SteveRokoko.EditorTools
{
    sealed class SteveRokokoAndroidManifest : IPostGenerateGradleAndroidProject
    {
        const string AndroidNs = "http://schemas.android.com/apk/res/android";
        static readonly string[] Permissions =
        {
            "android.permission.INTERNET",
            "android.permission.WAKE_LOCK",
            "android.permission.CHANGE_WIFI_MULTICAST_STATE",
            "android.permission.ACCESS_WIFI_STATE",
        };

        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifest))
            {
                Debug.LogWarning("[SteveRokoko] AndroidManifest.xml not found at " + manifest + ": Wi-Fi permissions not added");
                return;
            }

            var doc = new XmlDocument();
            doc.Load(manifest);
            var root = doc.DocumentElement;
            if (root == null) return;
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("android", AndroidNs);
            int added = 0;
            foreach (string p in Permissions)
            {
                if (root.SelectSingleNode($"uses-permission[@android:name='{p}']", ns) != null) continue;
                var e = doc.CreateElement("uses-permission");
                e.SetAttribute("name", AndroidNs, p);
                root.PrependChild(e);
                added++;
            }

            if (added > 0)
            {
                doc.Save(manifest);
                Debug.Log($"[SteveRokoko] Added {added} Wi-Fi permission(s) to {manifest}");
            }
        }
    }
}
