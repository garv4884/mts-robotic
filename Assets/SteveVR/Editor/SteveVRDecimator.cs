// STEVE > VR > Build Quest anatomy LODs: simplified copies of the heavy anatomy meshes of the surgical scenes, for
// the Quest (see SteveVRMeshLOD). Vertex clustering: vertices that fall in the same grid cell merge into their
// average, triangles that collapse are dropped; the cell size is solved for a target triangle count per mesh.
// Copies go to Assets/SteveVR/QuestLOD, the original -> copy map to Assets/SteveVR/Resources/SteveVRMeshLOD.asset.
// Blender is not needed (the .blend models are read through Unity's own import).

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SteveVR.EditorTools
{
    public static class SteveVRDecimator
    {
        public static readonly string[] Scenes = { "Assets/Thymectomy.unity", "Assets/Nephrectomy.unity", "Assets/LiverResection.unity" };
        const string OutDir = "Assets/SteveVR/QuestLOD";
        const string MapPath = "Assets/SteveVR/Resources/SteveVRMeshLOD.asset";
        const int MinTriangles = 8000; // smaller meshes are left as they are

        // Thin-walled models whose inner and outer surfaces sit too close for vertex clustering (they turn pitted at any
        // useful ratio): kept at full detail.
        static readonly HashSet<string> Keep = new HashSet<string> { "anatomical-heart" };

        /// <summary>
        /// Target size: only the extreme meshes (the 607 k scapula) are cut hard; dense organs keep a third (thin-walled
        /// ones like the heart turn pitted when clustered harder), medium ones about half.
        /// </summary>
        public static int TargetFor(int tris)
            => tris > 400000 ? 40000 : tris > 50000 ? tris / 3 : tris / 2;

        [MenuItem("STEVE/VR/Build Quest anatomy LODs")]
        public static void BuildAll()
        {
            var list = Candidates();
            int i = 0;
            try
            {
                foreach (var (path, mesh) in list)
                {
                    EditorUtility.DisplayProgressBar("Quest anatomy LODs", mesh.name, (float)i++ / list.Count);
                    DecimateAndRegister(path, mesh.name);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            Debug.Log("[SteveVR] Quest anatomy LODs: " + list.Count + " meshes simplified.\n" + Report());
        }

        /// <summary>Heavy meshes (model files only) used by the surgical scenes.</summary>
        public static List<(string path, Mesh mesh)> Candidates()
        {
            var result = new List<(string, Mesh)>();
            var seen = new HashSet<Mesh>();
            foreach (var dep in AssetDatabase.GetDependencies(Scenes, true))
            {
                string ext = Path.GetExtension(dep).ToLowerInvariant();
                if (ext != ".blend" && ext != ".obj" && ext != ".fbx" && ext != ".dae") continue;
                if (dep.Contains("/dvrk/") || dep.Contains("psm_model") || dep.Contains("ECM_model")) continue; // the robot itself
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(dep))
                    if (o is Mesh m && seen.Add(m) && !Keep.Contains(m.name) && Triangles(m) >= MinTriangles) result.Add((dep, m));
            }

            result.Sort((a, b) => Triangles(b.Item2).CompareTo(Triangles(a.Item2)));
            return result;
        }

        /// <summary>One line per candidate: model | mesh | triangles (for driving the tool step by step).</summary>
        public static string ListCandidates()
        {
            var s = new System.Text.StringBuilder();
            foreach (var (path, mesh) in Candidates()) s.Append(path).Append('|').Append(mesh.name).Append('|').Append(Triangles(mesh)).Append('\n');
            return s.ToString();
        }

        public static string DecimateAndRegister(string modelPath, string meshName)
        {
            Mesh src = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(modelPath))
                if (o is Mesh m && m.name == meshName) { src = m; break; }
            if (src == null) return "not found: " + modelPath + " " + meshName;

            int before = Triangles(src);
            var lod = Decimate(src, TargetFor(before));
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets/SteveVR", "QuestLOD");
            string file = OutDir + "/" + Safe(Path.GetFileNameWithoutExtension(modelPath) + "_" + meshName) + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(file);
            if (existing != null)
            {
                EditorUtility.CopySerialized(lod, existing);
                lod = existing;
            }
            else AssetDatabase.CreateAsset(lod, file);

            var map = LoadMap();
            map.pairs.RemoveAll(p => p.original == src || p.original == null);
            map.pairs.Add(new SteveVRMeshLOD.Pair { original = src, quest = lod });
            EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssets();
            return meshName + ": " + before + " -> " + Triangles(lod) + " triangles";
        }

        public static string Report()
        {
            var map = AssetDatabase.LoadAssetAtPath<SteveVRMeshLOD>(MapPath);
            if (map == null) return "no map";
            long a = 0, b = 0;
            foreach (var p in map.pairs) if (p.original && p.quest) { a += Triangles(p.original); b += Triangles(p.quest); }
            return map.pairs.Count + " meshes: " + a + " -> " + b + " triangles";
        }

        static SteveVRMeshLOD LoadMap()
        {
            var map = AssetDatabase.LoadAssetAtPath<SteveVRMeshLOD>(MapPath);
            if (map != null) return map;
            if (!AssetDatabase.IsValidFolder("Assets/SteveVR/Resources")) AssetDatabase.CreateFolder("Assets/SteveVR", "Resources");
            map = ScriptableObject.CreateInstance<SteveVRMeshLOD>();
            AssetDatabase.CreateAsset(map, MapPath);
            return map;
        }

        static string Safe(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace('.', '_').Replace(' ', '_');
        }

        public static int Triangles(Mesh m)
        {
            long t = 0;
            for (int i = 0; i < m.subMeshCount; i++) t += m.GetIndexCount(i) / 3;
            return (int)t;
        }

        // ------------------------------------------------------------------ vertex clustering

        public static Mesh Decimate(Mesh src, int targetTris)
        {
            var v = src.vertices;
            var uv = src.uv;
            var col = src.colors;
            var subs = new int[src.subMeshCount][];
            double area = 0;
            for (int s = 0; s < subs.Length; s++)
            {
                subs[s] = src.GetTriangles(s);
                var t = subs[s];
                for (int i = 0; i + 2 < t.Length; i += 3)
                    area += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude * 0.5;
            }

            // A closed surface of area A sampled at cell size h has about A/h^2 vertices and twice as many triangles.
            float h = (float)System.Math.Sqrt(area / System.Math.Max(1, targetTris / 2));
            Mesh best = null;
            for (int iter = 0; iter < 5; iter++)
            {
                var m = Cluster(src.name, v, uv, col, subs, h, src.bounds.min);
                int n = Triangles(m);
                if (best != null) Object.DestroyImmediate(best);
                best = m;
                if (Mathf.Abs(n - targetTris) < targetTris * 0.15f) break;
                h *= Mathf.Sqrt((float)n / targetTris); // more triangles than wanted -> bigger cells
            }

            return best;
        }

        static Mesh Cluster(string name, Vector3[] v, Vector2[] uv, Color[] col, int[][] subs, float h, Vector3 origin)
        {
            var index = new Dictionary<long, int>(v.Length / 4);
            var remap = new int[v.Length];
            var sumP = new List<Vector3>();
            var sumUV = new List<Vector2>();
            var sumC = new List<Color>();
            var count = new List<int>();
            bool hasUV = uv != null && uv.Length == v.Length, hasC = col != null && col.Length == v.Length;
            float inv = 1f / h;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 p = v[i] - origin;
                long x = (long)Mathf.Floor(p.x * inv), y = (long)Mathf.Floor(p.y * inv), z = (long)Mathf.Floor(p.z * inv);
                long key = (x & 0x1FFFFF) | ((y & 0x1FFFFF) << 21) | ((z & 0x1FFFFF) << 42);
                if (!index.TryGetValue(key, out int c))
                {
                    c = sumP.Count;
                    index[key] = c;
                    sumP.Add(Vector3.zero);
                    sumUV.Add(Vector2.zero);
                    sumC.Add(Color.clear);
                    count.Add(0);
                }

                remap[i] = c;
                sumP[c] += v[i];
                if (hasUV) sumUV[c] += uv[i];
                if (hasC) sumC[c] += col[i];
                count[c]++;
            }

            var outV = new Vector3[sumP.Count];
            var outUV = hasUV ? new Vector2[sumP.Count] : null;
            var outC = hasC ? new Color[sumP.Count] : null;
            for (int c = 0; c < outV.Length; c++)
            {
                float k = 1f / count[c];
                outV[c] = sumP[c] * k;
                if (hasUV) outUV[c] = sumUV[c] * k;
                if (hasC) outC[c] = sumC[c] * k;
            }

            var mesh = new Mesh { name = name + " (Quest)", indexFormat = outV.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = outV;
            if (hasUV) mesh.uv = outUV;
            if (hasC) mesh.colors = outC;
            mesh.subMeshCount = subs.Length;
            var seen = new HashSet<(int, int, int)>();
            for (int s = 0; s < subs.Length; s++)
            {
                var t = subs[s];
                var outT = new List<int>(t.Length / 4);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = remap[t[i]], b = remap[t[i + 1]], c = remap[t[i + 2]];
                    if (a == b || b == c || a == c) continue; // collapsed
                    // Same triangle twice (any winding start) is dropped; the opposite winding is a different face.
                    int lo = Mathf.Min(a, Mathf.Min(b, c));
                    var key = lo == a ? (a, b, c) : lo == b ? (b, c, a) : (c, a, b);
                    if (!seen.Add(key)) continue;
                    outT.Add(a); outT.Add(b); outT.Add(c);
                }

                mesh.SetTriangles(outT, s, false);
            }

            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
