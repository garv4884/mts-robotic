// SHARED FILE: an identical copy lives in both projects
//   OramaVRMedical/Assets/SteveLink/Runtime/SteveLinkProtocol.cs
//   STEVE-main/Assets/SteveLink/Runtime/SteveLinkProtocol.cs
// Keep them in sync (see OramaVRMedical/Docs/Level3-STEVE-Integration.md).
//
// The hand-off between the OramaVR Medical (MAGES) app and the STEVE robotic-surgery app on Quest:
//   MAGES -> STEVE : stevesim://start?v=1&session=..&task=..&input=..&limit=..&return=oramavrmedical
//   STEVE -> MAGES : oramavrmedical://steve-result?v=1&session=..&task=..&status=..&<metrics>
// On Android the URIs travel as VIEW intents; in the Editor / on desktop as files in a shared temp folder.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace OramaVR.SteveLink
{
    /// <summary>What MAGES asks STEVE to run.</summary>
    [Serializable]
    public sealed class SteveLaunchRequest
    {
        public string session = "";
        public string task = "Training1_LR";
        public string input = "gloves";       // gloves | coilpro | hands | controllers
        public float limitSeconds = 600f;
        public string returnScheme = SteveLinkProtocol.MagesScheme;
        // Added 2026-11-24 (still v1: older readers ignore it). The Rokoko Coil Pro frame's yaw in the Quest floor space
        // (degrees), measured by OramaVR's start-up calibration; NaN = not calibrated / no Coil Pro.
        public float coilYaw = float.NaN;

        public string ToUri()
        {
            return SteveLinkProtocol.SteveScheme + "://start?" + SteveLinkProtocol.Query(new Dictionary<string, string>
            {
                { "v", SteveLinkProtocol.Version.ToString(CultureInfo.InvariantCulture) },
                { "session", session },
                { "task", task },
                { "input", input },
                { "limit", limitSeconds.ToString("0", CultureInfo.InvariantCulture) },
                { "return", returnScheme },
                { "coilyaw", float.IsNaN(coilYaw) ? "" : coilYaw.ToString("0.##", CultureInfo.InvariantCulture) },
            });
        }

        public static SteveLaunchRequest FromUri(string uri)
        {
            if (!SteveLinkProtocol.TryParse(uri, SteveLinkProtocol.SteveScheme, "start", out var q)) return null;
            var r = new SteveLaunchRequest();
            if (q.TryGetValue("session", out var s)) r.session = s;
            if (q.TryGetValue("task", out var t) && t.Length > 0) r.task = t;
            if (q.TryGetValue("input", out var i) && i.Length > 0) r.input = i;
            if (q.TryGetValue("limit", out var l)) r.limitSeconds = SteveLinkProtocol.F(l, 600f);
            if (q.TryGetValue("return", out var ret) && ret.Length > 0) r.returnScheme = ret;
            if (q.TryGetValue("coilyaw", out var cy) && cy.Length > 0) r.coilYaw = SteveLinkProtocol.F(cy, float.NaN);
            return r;
        }
    }

    /// <summary>What STEVE reports back when the task ends.</summary>
    [Serializable]
    public sealed class SteveResult
    {
        public string session = "";
        public string task = "";
        public string status = "completed";   // completed | timeout | aborted | unavailable
        public float timeSeconds;
        public int targetsReached;
        public int targetsTotal;
        public float pathLeft;                // metres of tool-tip travel
        public float pathRight;
        public int clutches;
        public int grasps;
        public int drops;
        public int contacts;                  // instrument tip into the equipment / touching an obstacle (count)
        public float score;                   // 0..100
        public bool simulated;                // produced by the MAGES Editor stand-in, not by STEVE
        // Added 2026-11-20 (still protocol v1: extra keys are ignored by older readers).
        public float outOfViewSeconds;        // engaged instrument tip outside the endoscope image
        public int pauses;                    // times the trainee paused / held the arms
        public string view = "";              // surgeon | console | overview (VR view used at the end)
        public string input = "";             // controllers | hands | gloves
        public string scale = "";             // motion scale used, e.g. "1:2"
        public string finishedUtc = "";       // when STEVE ended the task (ISO 8601, UTC)
        // Added 2026-11-21 (still v1): every trainee error, and the score line by line.
        public int toolClashes;               // the two instruments collided
        public int tissueDamage;              // a tool went more than 5 mm into an organ (procedures)
        public int missedGrasps;              // jaws closed at an object / target that was not grasped
        public float contactSeconds;          // time an instrument tip was in the equipment / on an obstacle
        public float maxPushMm;               // deepest an instrument tip went into the equipment (mm)
        public int hardContacts;              // instrument tip right through a part / more than 8 mm into the equipment
        public string breakdown = "";         // "label:points;label:points" (completion, then each penalty)

        public bool Completed => status == "completed";

        public string ToUri()
        {
            var inv = CultureInfo.InvariantCulture;
            return SteveLinkProtocol.MagesScheme + "://steve-result?" + SteveLinkProtocol.Query(new Dictionary<string, string>
            {
                { "v", SteveLinkProtocol.Version.ToString(inv) },
                { "session", session },
                { "task", task },
                { "status", status },
                { "time", timeSeconds.ToString("0.0", inv) },
                { "targets", targetsReached.ToString(inv) },
                { "targetsTotal", targetsTotal.ToString(inv) },
                { "pathL", pathLeft.ToString("0.000", inv) },
                { "pathR", pathRight.ToString("0.000", inv) },
                { "clutch", clutches.ToString(inv) },
                { "grasps", grasps.ToString(inv) },
                { "drops", drops.ToString(inv) },
                { "contacts", contacts.ToString(inv) },
                { "score", score.ToString("0.0", inv) },
                { "sim", simulated ? "1" : "0" },
                { "oov", outOfViewSeconds.ToString("0.0", inv) },
                { "pauses", pauses.ToString(inv) },
                { "view", view ?? "" },
                { "input", input ?? "" },
                { "scale", scale ?? "" },
                { "finished", finishedUtc ?? "" },
                { "clashes", toolClashes.ToString(inv) },
                { "tissue", tissueDamage.ToString(inv) },
                { "missed", missedGrasps.ToString(inv) },
                { "contactTime", contactSeconds.ToString("0.0", inv) },
                { "push", maxPushMm.ToString("0.0", inv) },
                { "hard", hardContacts.ToString(inv) },
                { "breakdown", breakdown ?? "" },
            });
        }

        public static SteveResult FromUri(string uri)
        {
            if (!SteveLinkProtocol.TryParse(uri, SteveLinkProtocol.MagesScheme, "steve-result", out var q)) return null;
            string G(string k) => q.TryGetValue(k, out var v) ? v : "";
            return new SteveResult
            {
                session = G("session"),
                task = G("task"),
                status = G("status").Length > 0 ? G("status") : "completed",
                timeSeconds = SteveLinkProtocol.F(G("time"), 0f),
                targetsReached = SteveLinkProtocol.I(G("targets")),
                targetsTotal = SteveLinkProtocol.I(G("targetsTotal")),
                pathLeft = SteveLinkProtocol.F(G("pathL"), 0f),
                pathRight = SteveLinkProtocol.F(G("pathR"), 0f),
                clutches = SteveLinkProtocol.I(G("clutch")),
                grasps = SteveLinkProtocol.I(G("grasps")),
                drops = SteveLinkProtocol.I(G("drops")),
                contacts = SteveLinkProtocol.I(G("contacts")),
                score = Mathf.Clamp(SteveLinkProtocol.F(G("score"), 0f), 0f, 100f),
                simulated = G("sim") == "1",
                outOfViewSeconds = SteveLinkProtocol.F(G("oov"), 0f),
                pauses = SteveLinkProtocol.I(G("pauses")),
                view = G("view"),
                input = G("input"),
                scale = G("scale"),
                finishedUtc = G("finished"),
                toolClashes = SteveLinkProtocol.I(G("clashes")),
                tissueDamage = SteveLinkProtocol.I(G("tissue")),
                missedGrasps = SteveLinkProtocol.I(G("missed")),
                contactSeconds = SteveLinkProtocol.F(G("contactTime"), 0f),
                maxPushMm = SteveLinkProtocol.F(G("push"), 0f),
                hardContacts = SteveLinkProtocol.I(G("hard")),
                breakdown = G("breakdown"),
            };
        }

        /// <summary>The breakdown as (label, points) lines, for a report.</summary>
        public List<KeyValuePair<string, float>> BreakdownLines()
        {
            var lines = new List<KeyValuePair<string, float>>();
            if (string.IsNullOrEmpty(breakdown)) return lines;
            foreach (var part in breakdown.Split(';'))
            {
                int c = part.LastIndexOf(':');
                if (c <= 0) continue;
                lines.Add(new KeyValuePair<string, float>(part.Substring(0, c), SteveLinkProtocol.F(part.Substring(c + 1), 0f)));
            }

            return lines;
        }
    }

    public static class SteveLinkProtocol
    {
        public const int Version = 1;
        public const string SteveScheme = "stevesim";
        public const string MagesScheme = "oramavrmedical";

        /// <summary>Editor / desktop transport: both apps read and write this folder.</summary>
        public static string ExchangeDir => Path.Combine(Path.GetTempPath(), "OramaVR-SteveLink");

        public static string LaunchFile => Path.Combine(ExchangeDir, "launch.uri");
        public static string ResultFile => Path.Combine(ExchangeDir, "result.uri");

        public static string NewSessionId() => DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-" + UnityEngine.Random.Range(1000, 9999);

        /// <summary>Opens a deep link: an Android VIEW intent on device, a file drop in the Editor / desktop.</summary>
        public static bool Send(string uri, string desktopFile)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                using (var parsed = uriClass.CallStatic<AndroidJavaObject>("parse", uri))
                using (var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.VIEW", parsed))
                {
                    intent.Call<AndroidJavaObject>("addFlags", 0x10000000); // FLAG_ACTIVITY_NEW_TASK
                    activity.Call("startActivity", intent);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteveLink] could not open " + uri + ": " + e.Message);
                return false;
            }
#else
            try
            {
                Directory.CreateDirectory(ExchangeDir);
                File.WriteAllText(desktopFile, uri);
                Debug.Log("[SteveLink] (desktop) wrote " + desktopFile + ": " + uri);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteveLink] could not write " + desktopFile + ": " + e.Message);
                return false;
            }
#endif
        }

        /// <summary>Android: is there an app that handles this scheme (STEVE installed)? Always true elsewhere.</summary>
        public static bool CanOpen(string scheme)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var pm = activity.Call<AndroidJavaObject>("getPackageManager"))
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                using (var parsed = uriClass.CallStatic<AndroidJavaObject>("parse", scheme + "://probe"))
                using (var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.VIEW", parsed))
                using (var list = pm.Call<AndroidJavaObject>("queryIntentActivities", intent, 0))
                {
                    return list.Call<int>("size") > 0;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteveLink] scheme check failed: " + e.Message);
                return true; // do not block the hand-off on a failed check
            }
#else
            return true;
#endif
        }

        /// <summary>Reads and deletes a desktop exchange file, or null.</summary>
        public static string TakeFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string s = File.ReadAllText(path).Trim();
                File.Delete(path);
                return s.Length > 0 ? s : null;
            }
            catch
            {
                return null;
            }
        }

        public static string Query(Dictionary<string, string> values)
        {
            var sb = new StringBuilder();
            foreach (var kv in values)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }

            return sb.ToString();
        }

        public static bool TryParse(string uri, string scheme, string host, out Dictionary<string, string> query)
        {
            query = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(uri)) return false;
            string prefix = scheme + "://" + host;
            if (!uri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            int q = uri.IndexOf('?');
            if (q < 0) return true;
            foreach (var part in uri.Substring(q + 1).Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = Uri.UnescapeDataString(eq < 0 ? part : part.Substring(0, eq));
                string v = eq < 0 ? "" : Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                query[k] = v;
            }

            return true;
        }

        public static float F(string s, float fallback) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

        public static int I(string s) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}
