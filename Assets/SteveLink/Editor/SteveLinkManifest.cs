// SHARED FILE (both projects, only the two constants differ).
// Adds the deep-link intent filter for this app's scheme to the main (launcher) activity, and a <queries>
// entry for the other app's scheme (Android 11+ package visibility, used to check that it is installed).
// Runs on every Android build; no custom AndroidManifest.xml to maintain.

#if UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace OramaVR.SteveLink.EditorTools
{
    public sealed class SteveLinkManifest : IPostGenerateGradleAndroidProject
    {
        private const string OwnScheme = OramaVR.SteveLink.SteveLinkProtocol.SteveScheme;
        private const string OtherScheme = OramaVR.SteveLink.SteveLinkProtocol.MagesScheme;
        private const string AndroidNs = "http://schemas.android.com/apk/res/android";

        public int callbackOrder => 10000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // path = <gradle>/unityLibrary; the activity may be declared there or in the launcher module.
            foreach (var manifest in new[]
                     {
                         Path.Combine(path, "src/main/AndroidManifest.xml"),
                         Path.Combine(path, "../launcher/src/main/AndroidManifest.xml"),
                     })
            {
                if (File.Exists(manifest)) Patch(manifest);
            }
        }

        private static void Patch(string file)
        {
            var doc = new XmlDocument();
            doc.Load(file);
            var root = doc.DocumentElement;
            if (root == null) return;
            bool changed = false;

            foreach (XmlElement activity in doc.GetElementsByTagName("activity"))
            {
                if (!IsLauncher(activity) || HasScheme(activity, OwnScheme)) continue;
                var filter = doc.CreateElement("intent-filter");
                filter.AppendChild(Named(doc, "action", "android.intent.action.VIEW"));
                filter.AppendChild(Named(doc, "category", "android.intent.category.DEFAULT"));
                filter.AppendChild(Named(doc, "category", "android.intent.category.BROWSABLE"));
                var data = doc.CreateElement("data");
                SetAndroid(doc, data, "scheme", OwnScheme);
                filter.AppendChild(data);
                activity.AppendChild(filter);

                // A second launch must reach the running activity (onNewIntent -> Application.deepLinkActivated).
                if (!activity.HasAttribute("launchMode", AndroidNs)) SetAndroid(doc, activity, "launchMode", "singleTask");
                changed = true;
            }

            if (root.SelectSingleNode("queries") == null && changed)
            {
                var queries = doc.CreateElement("queries");
                var intent = doc.CreateElement("intent");
                intent.AppendChild(Named(doc, "action", "android.intent.action.VIEW"));
                var data = doc.CreateElement("data");
                SetAndroid(doc, data, "scheme", OtherScheme);
                intent.AppendChild(data);
                queries.AppendChild(intent);
                root.InsertBefore(queries, root.FirstChild);
            }

            if (!changed) return;
            doc.Save(file);
            Debug.Log("[SteveLink] deep link '" + OwnScheme + "://' added to " + file);
        }

        private static bool IsLauncher(XmlElement activity)
        {
            foreach (XmlElement f in activity.GetElementsByTagName("intent-filter"))
            {
                bool main = false, launcher = false;
                foreach (XmlElement c in f.ChildNodes.OfType())
                {
                    string n = c.GetAttribute("name", AndroidNs);
                    if (c.Name == "action" && n == "android.intent.action.MAIN") main = true;
                    if (c.Name == "category" && n == "android.intent.category.LAUNCHER") launcher = true;
                }

                if (main && launcher) return true;
            }

            return false;
        }

        private static bool HasScheme(XmlElement activity, string scheme)
        {
            foreach (XmlElement d in activity.GetElementsByTagName("data"))
            {
                if (d.GetAttribute("scheme", AndroidNs) == scheme) return true;
            }

            return false;
        }

        private static XmlElement Named(XmlDocument doc, string tag, string name)
        {
            var e = doc.CreateElement(tag);
            SetAndroid(doc, e, "name", name);
            return e;
        }

        /// <summary>android:attr="value" with the android: prefix (XmlDocument would invent one otherwise).</summary>
        private static void SetAndroid(XmlDocument doc, XmlElement e, string attr, string value)
        {
            var a = doc.CreateAttribute("android", attr, AndroidNs);
            a.Value = value;
            e.Attributes.Append(a);
        }
    }

    internal static class XmlExtensions
    {
        public static System.Collections.Generic.IEnumerable<XmlElement> OfType(this XmlNodeList nodes)
        {
            foreach (XmlNode n in nodes)
            {
                if (n is XmlElement e) yield return e;
            }
        }
    }
}
#endif
