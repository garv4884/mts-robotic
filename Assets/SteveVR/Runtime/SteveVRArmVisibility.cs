// Shows the PSM arms' insertion spines in VR.
// STEVE hides each arm's spine (psmN_pitch_end_link: the long upright link with the instrument carriage) on Play with
// MakeInvisibleOnPlay, so it never gets in the way of its desktop endoscope view. In VR the trainee stands next to the
// arms, and without the spine each arm looks broken: the bars end in mid-air and the instrument housing floats beside
// the remote centre with nothing holding it. In VR only (desktop STEVE is unchanged):
//  * MakeInvisibleOnPlay is switched off before its Start runs, so the spine keeps its own material;
//  * the spine goes on a layer the headset draws in the room views but the endoscope cameras (the big screen) and the
//    console view do not, so the endoscopic image stays exactly as STEVE shows it.

using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace SteveVR
{
    public static class SteveVRArmVisibility
    {
        /// <summary>Drawn by the headset in the room views only (not by the endoscope cameras, not in the console view).</summary>
        public const int RoomOnlyLayer = 28;

        const string SpineMaterial = "rgba-0.75294-0.75294-0.75294-1"; // the spine's own material in STEVE's scenes

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() => SceneManager.sceneLoaded += (s, m) => Reveal();

        /// <summary>Runs on every scene load, before the scene's Start methods (so before MakeInvisibleOnPlay acts).</summary>
        public static int Reveal()
        {
            if (!XRSettings.isDeviceActive && !XRSettings.enabled && !SteveVRRig.ForceWithoutXR) return 0;
            int n = 0;
            Material fallback = null;
            foreach (var c in Object.FindObjectsByType<MakeInvisibleOnPlay>(FindObjectsInactive.Include))
            {
                if (c.GetComponentInParent<RosSharp.Urdf.UrdfLink>() == null) continue; // only the robot's links
                c.enabled = false; // its Start (which swaps in the invisible material) never runs
                var r = c.GetComponent<Renderer>();
                if (r == null) continue;
                // Already hidden (the scene had started before this ran): put the spine's own material back.
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Invisible"))
                {
                    if (fallback == null)
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                            if (m.name == SpineMaterial) { fallback = m; break; }
                    if (fallback != null) r.sharedMaterial = fallback;
                }

                c.gameObject.layer = RoomOnlyLayer;
                n++;
            }

            return n;
        }
    }
}
