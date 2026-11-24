// Quest stand-ins for STEVE's heavy anatomy meshes. The surgical scenes (Thymectomy, Nephrectomy, LiverResection)
// carry 1-1.3 M triangles of anatomy (a 607 k-triangle scapula, a 341 k small intestine...), and in VR every frame
// is drawn three times (two eyes in one pass, plus the two endoscope cameras). The editor tool
// STEVE > VR > Build Quest anatomy LODs writes simplified copies; on the headset SteveVRRig swaps them in when a
// scene loads. Desktop STEVE and the original model files are untouched.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace SteveVR
{
    public sealed class SteveVRMeshLOD : ScriptableObject
    {
        [Serializable]
        public struct Pair
        {
            public Mesh original;
            public Mesh quest;
        }

        public List<Pair> pairs = new List<Pair>();

        static Dictionary<Mesh, Mesh> map;

        /// <summary>Swaps every mapped mesh (renderers and colliders) in the loaded scenes. Returns how many.</summary>
        public static int Apply()
        {
            if (map == null)
            {
                map = new Dictionary<Mesh, Mesh>();
                var asset = Resources.Load<SteveVRMeshLOD>("SteveVRMeshLOD");
                if (asset != null)
                    foreach (var p in asset.pairs)
                        if (p.original != null && p.quest != null) map[p.original] = p.quest;
            }

            if (map.Count == 0) return 0;
            int n = 0;
            foreach (var mf in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include))
                if (mf.sharedMesh != null && map.TryGetValue(mf.sharedMesh, out var q)) { mf.sharedMesh = q; n++; }
            foreach (var mc in UnityEngine.Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include))
                if (mc.sharedMesh != null && map.TryGetValue(mc.sharedMesh, out var q)) mc.sharedMesh = q;
            return n;
        }
    }
}
