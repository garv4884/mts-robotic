// A robotic operating theatre built around STEVE's robot and table for the VR room view, in place of the skybox:
// tiled floor, OR-green walls, ceiling with light panels, two surgical lights over the field, the patient under a
// sterile drape with a window at the work site, an anaesthesia station with a vitals monitor, a back table, an
// IV pole, a door and a wall clock. Primitives only (no assets to import), all on SteveVRRig.VRLayer, so the
// endoscope cameras never see any of it and the endoscope image stays exactly as in desktop STEVE.
// Nothing casts shadows: the walls and ceiling would otherwise shade the whole room from the scene's
// directional light (and shadows are costly on Quest).

using UnityEngine;
using UnityEngine.Rendering;

namespace SteveVR
{
    public static class SteveVRTheatre
    {
        const float RoomHalf = 4.5f, RoomHeight = 3.2f;

        static Shader standard, unlit;

        /// <summary>
        /// Builds the theatre for this scene. worksite: where the endoscope looks; floorY: floor height;
        /// table: the operating table's bounds; trainee: where the trainee stands (kept clear).
        /// </summary>
        public static GameObject Build(Vector3 worksite, float floorY, Bounds table, Bounds robot, Vector3 trainee, Vector2 field)
            => Build(worksite, floorY, table, robot, trainee, field, null);

        /// <summary>
        /// closedBody: the patient's insufflated, draped abdomen / chest as a dome over the surgical field (centre,
        /// size), whose top passes through the ports; null = an open drape window showing the field.
        /// </summary>
        public static GameObject Build(Vector3 worksite, float floorY, Bounds table, Bounds robot, Vector3 trainee, Vector2 field, Bounds? closedBody)
        {
            standard = Shader.Find("Standard");
            unlit = Resources.Load<Shader>("SteveVRUnlit");
            var root = new GameObject("[SteveVR Theatre]");
            var t = root.transform;

            // Room centred between the table and the robot, aligned with the world axes (the table runs along z).
            Vector3 c = (table.center + robot.center) * 0.5f;
            c.y = floorY;
            var floorMat = Lit(new Color(0.42f, 0.50f, 0.50f), 0.55f);
            var wallMat = Lit(new Color(0.62f, 0.78f, 0.75f), 0.2f);
            var wallLow = Lit(new Color(0.42f, 0.58f, 0.56f), 0.3f);
            var ceilMat = Flat(new Color(0.78f, 0.80f, 0.81f)); // evenly lit by the ceiling panels
            var steel = Lit(new Color(0.70f, 0.72f, 0.74f), 0.8f);
            var darkSteel = Lit(new Color(0.30f, 0.32f, 0.35f), 0.6f);
            var drape = Lit(new Color(0.10f, 0.24f, 0.28f), 0.05f);
            var drapeDark = Lit(new Color(0.07f, 0.17f, 0.20f), 0.05f);
            var light = Flat(new Color(0.97f, 0.97f, 0.93f));
            var screenBlack = Flat(new Color(0.02f, 0.03f, 0.04f));

            // Floor with a subtle tile grid, walls (darker band at the bottom), ceiling.
            Box(t, c + new Vector3(0f, -0.03f, 0f), new Vector3(RoomHalf * 2f, 0.06f, RoomHalf * 2f), floorMat, "Floor");
            var grout = Lit(new Color(0.30f, 0.36f, 0.36f), 0.3f);
            for (float g = -RoomHalf + 0.6f; g < RoomHalf; g += 0.6f)
            {
                Box(t, c + new Vector3(g, 0.001f, 0f), new Vector3(0.012f, 0.002f, RoomHalf * 2f), grout, "Grout");
                Box(t, c + new Vector3(0f, 0.001f, g), new Vector3(RoomHalf * 2f, 0.002f, 0.012f), grout, "Grout");
            }

            for (int i = 0; i < 4; i++)
            {
                Quaternion q = Quaternion.Euler(0f, 90f * i, 0f);
                Vector3 n = q * Vector3.forward;
                Box(t, c + n * RoomHalf + Vector3.up * RoomHeight * 0.5f, Rot(q, new Vector3(RoomHalf * 2f, RoomHeight, 0.1f)), wallMat, "Wall");
                Box(t, c + n * (RoomHalf - 0.06f) + Vector3.up * 0.55f, Rot(q, new Vector3(RoomHalf * 2f, 1.1f, 0.02f)), wallLow, "WallBand");
            }

            Box(t, c + Vector3.up * (RoomHeight + 0.05f), new Vector3(RoomHalf * 2f, 0.1f, RoomHalf * 2f), ceilMat, "Ceiling");
            for (int ix = -1; ix <= 1; ix += 2)
                for (int iz = -1; iz <= 1; iz++)
                    Box(t, c + new Vector3(ix * 1.6f, RoomHeight - 0.01f, iz * 2.2f), new Vector3(1.2f, 0.02f, 0.6f), light, "CeilingLight");

            // Surgical lights: two lamp heads over the field on ceiling arms.
            for (int i = -1; i <= 1; i += 2)
            {
                Vector3 head = worksite + new Vector3(0.25f * i, 1.35f, 0.45f * i);
                head.y = Mathf.Min(head.y, floorY + RoomHeight - 0.5f);
                var lamp = new GameObject("SurgicalLight").transform;
                lamp.SetParent(t, false);
                lamp.position = head;
                lamp.rotation = Quaternion.LookRotation(worksite - head) * Quaternion.Euler(90f, 0f, 0f);
                Prim(PrimitiveType.Cylinder, lamp, Vector3.zero, Quaternion.identity, new Vector3(0.62f, 0.05f, 0.62f), steel, "Housing");
                Prim(PrimitiveType.Cylinder, lamp, new Vector3(0f, -0.052f, 0f), Quaternion.identity, new Vector3(0.5f, 0.004f, 0.5f), light, "Lens");
                Prim(PrimitiveType.Cylinder, lamp, new Vector3(0f, 0.08f, 0f), Quaternion.identity, new Vector3(0.12f, 0.06f, 0.12f), darkSteel, "Hub");
                Vector3 mount = new Vector3(c.x + 0.4f * i, floorY + RoomHeight, head.z);
                Strut(t, head, mount, 0.05f, steel);
            }

            Patient(t, worksite, table, trainee, closedBody.HasValue ? Vector2.zero : field, drape, drapeDark);
            if (closedBody.HasValue)
            {
                // Insufflated body under the drape: the top half of an ellipsoid on the table, top through the ports.
                var b = closedBody.Value;
                Prim(PrimitiveType.Sphere, t, new Vector3(b.center.x, b.min.y, b.center.z), Quaternion.identity,
                    new Vector3(b.size.x, b.size.y * 2f, b.size.z), drape, "PatientDome");
                // The surgical site: a skin-coloured incise film around the ports on top of the dome.
                Prim(PrimitiveType.Sphere, t, new Vector3(b.center.x, b.min.y + 0.002f, b.center.z), Quaternion.identity,
                    new Vector3(b.size.x * 0.55f, b.size.y * 2f + 0.008f, b.size.z * 0.45f), Lit(new Color(0.78f, 0.6f, 0.52f), 0.35f), "IncisionFilm");
            }

            // Anaesthesia station at the head end of the table (the end farther from the work site), away from the trainee.
            float headSign = HeadSign(table, trainee); // the head end is the table end away from the trainee
            Vector3 headEnd = new Vector3(table.center.x, floorY, table.center.z + headSign * (table.extents.z + 0.75f));
            if ((headEnd - trainee).sqrMagnitude < 1.2f) headEnd.x += 1.2f * Mathf.Sign(headEnd.x - trainee.x);
            var cart = Lit(new Color(0.85f, 0.86f, 0.84f), 0.3f);
            Box(t, headEnd + new Vector3(-0.55f, 0.65f, 0f), new Vector3(0.65f, 1.3f, 0.55f), cart, "AnaesthesiaMachine");
            Box(t, headEnd + new Vector3(-0.55f, 1.32f, 0f), new Vector3(0.66f, 0.04f, 0.56f), darkSteel, "MachineTop");
            Monitor(t, headEnd + new Vector3(-0.55f, 1.62f, 0f), Quaternion.LookRotation(new Vector3(worksite.x, 0f, worksite.z) - new Vector3(headEnd.x, 0f, headEnd.z)), screenBlack, darkSteel);
            Box(t, headEnd + new Vector3(0.45f, 0.9f, 0f), new Vector3(0.04f, 1.8f, 0.04f), steel, "MonitorPole");
            Monitor(t, headEnd + new Vector3(0.45f, 1.75f, 0f), Quaternion.LookRotation(trainee - (headEnd + new Vector3(0.45f, 1.75f, 0f))), screenBlack, darkSteel);

            // IV pole with a bag beside the head end.
            Vector3 iv = headEnd + new Vector3(0.9f, 0f, -0.35f * headSign);
            Prim(PrimitiveType.Cylinder, t, iv + Vector3.up * 0.95f, Quaternion.identity, new Vector3(0.025f, 0.95f, 0.025f), steel, "IVPole");
            Prim(PrimitiveType.Cylinder, t, iv + Vector3.up * 0.02f, Quaternion.identity, new Vector3(0.5f, 0.02f, 0.5f), darkSteel, "IVBase");
            Box(t, iv + new Vector3(0f, 1.72f, 0.06f), new Vector3(0.12f, 0.2f, 0.04f), Flat(new Color(0.85f, 0.9f, 0.95f)), "IVBag");

            // Back table with draped instruments, on the far side of the table from the trainee.
            Vector3 away = table.center - trainee;
            away.y = 0f;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.left;
            Vector3 back = new Vector3(table.center.x, floorY, table.center.z) + away * (table.extents.x + 1.1f);
            Box(t, back + Vector3.up * 0.88f, new Vector3(1.2f, 0.04f, 0.6f), drape, "BackTable");
            foreach (var leg in new[] { new Vector3(-0.55f, 0f, -0.25f), new Vector3(0.55f, 0f, -0.25f), new Vector3(-0.55f, 0f, 0.25f), new Vector3(0.55f, 0f, 0.25f) })
                Box(t, back + leg + Vector3.up * 0.43f, new Vector3(0.03f, 0.86f, 0.03f), steel, "Leg");
            for (int k = 0; k < 6; k++)
                Box(t, back + new Vector3(-0.45f + k * 0.18f, 0.905f, 0.05f), new Vector3(0.012f, 0.008f, 0.22f), steel, "Instrument");

            // Door and wall clock on the wall facing the trainee.
            Vector3 toWall = new Vector3(table.center.x, 0f, table.center.z) - new Vector3(trainee.x, 0f, trainee.z);
            Vector3 wallN = Mathf.Abs(toWall.x) > Mathf.Abs(toWall.z) ? new Vector3(Mathf.Sign(toWall.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(toWall.z));
            Vector3 wallP = c + wallN * (RoomHalf - 0.06f);
            Quaternion wallQ = Quaternion.LookRotation(-wallN);
            Vector3 side = Vector3.Cross(Vector3.up, wallN);
            Box(t, wallP + side * 2.6f + Vector3.up * 1.1f, Rot(wallQ, new Vector3(1.4f, 2.2f, 0.04f)), Lit(new Color(0.55f, 0.6f, 0.62f), 0.4f), "Door");
            Box(t, wallP + side * 2.6f + Vector3.up * 1.55f - wallN * 0.025f, Rot(wallQ, new Vector3(0.35f, 0.35f, 0.01f)), Flat(new Color(0.55f, 0.7f, 0.75f)), "DoorWindow");
            var clock = Prim(PrimitiveType.Cylinder, t, wallP + Vector3.up * 2.4f - wallN * 0.02f, wallQ * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.36f, 0.01f, 0.36f), Flat(new Color(0.95f, 0.95f, 0.95f)), "Clock");
            Prim(PrimitiveType.Cube, clock, new Vector3(0f, 1.2f, 0.12f), Quaternion.identity, new Vector3(0.04f, 1f, 0.4f), screenBlack, "Hand");

            SetLayerAndShadows(t);
            Combine(t);

            // A bright, shadowless "ceiling" light for the theatre only (culling mask = our layer): the room reads as a
            // lit operating theatre while the robot, the tissue and the endoscope image keep the scene's own lighting.
            var lightGo = new GameObject("TheatreLight");
            lightGo.transform.SetParent(t, false);
            lightGo.transform.rotation = Quaternion.Euler(70f, 30f, 0f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(1f, 0.98f, 0.94f);
            l.intensity = 0.9f;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << SteveVRRig.VRLayer;

            // Fill light from the opposite side, so no wall of the theatre is left in the dark.
            var fillGo = new GameObject("TheatreFill");
            fillGo.transform.SetParent(t, false);
            fillGo.transform.rotation = Quaternion.Euler(35f, 210f, 0f);
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.92f, 0.96f, 1f);
            fill.intensity = 0.55f;
            fill.shadows = LightShadows.None;
            fill.cullingMask = 1 << SteveVRRig.VRLayer;
            return root;
        }

        // One mesh per material: a few hundred primitives become about twenty draw calls on Quest.
        static void Combine(Transform root)
        {
            var groups = new System.Collections.Generic.Dictionary<Material, System.Collections.Generic.List<CombineInstance>>();
            var parts = root.GetComponentsInChildren<MeshFilter>(true);
            foreach (var mf in parts)
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mf.sharedMesh == null) continue;
                if (!groups.TryGetValue(mr.sharedMaterial, out var list)) groups[mr.sharedMaterial] = list = new System.Collections.Generic.List<CombineInstance>();
                list.Add(new CombineInstance { mesh = mf.sharedMesh, transform = root.worldToLocalMatrix * mf.transform.localToWorldMatrix });
            }

            foreach (var g in groups)
            {
                var mesh = new Mesh { name = "Theatre " + g.Key.name, indexFormat = IndexFormat.UInt32 };
                mesh.CombineMeshes(g.Value.ToArray(), true, true);
                var go = new GameObject("Theatre (" + g.Value.Count + ")");
                go.transform.SetParent(root, false);
                go.layer = SteveVRRig.VRLayer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = g.Key;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            var old = new System.Collections.Generic.List<GameObject>();
            foreach (Transform c in root)
                if (!c.name.StartsWith("Theatre (")) old.Add(c.gameObject);
            foreach (var go in old)
            {
                if (Application.isPlaying) Object.Destroy(go);
                else Object.DestroyImmediate(go);
            }
        }

        // The patient under a sterile drape: the drape covers the table except a window around the work site,
        // with a raised body outline, and an anaesthesia screen (drape bar) at the head end.
        static float HeadSign(Bounds table, Vector3 trainee) => table.center.z >= trainee.z ? 1f : -1f;

        static void Patient(Transform t, Vector3 worksite, Bounds table, Vector3 trainee, Vector2 field, Material drape, Material drapeDark)
        {
            float top = Mathf.Min(table.max.y, worksite.y - 0.005f) + 0.004f;
            float hx = field.x, hz = field.y; // half size of the window over the surgical field
            float x0 = table.min.x - 0.05f, x1 = table.max.x + 0.05f, z0 = table.min.z - 0.05f, z1 = table.max.z + 0.05f;
            void Sheet(float ax, float bx, float az, float bz, string name)
            {
                if (bx - ax < 0.01f || bz - az < 0.01f) return;
                Box(t, new Vector3((ax + bx) * 0.5f, top, (az + bz) * 0.5f), new Vector3(bx - ax, 0.01f, bz - az), drape, name);
            }

            if (hx <= 0f || hz <= 0f) Sheet(x0, x1, z0, z1, "Drape"); // closed patient: no window
            else
            {
                Sheet(x0, x1, z0, worksite.z - hz, "Drape");
                Sheet(x0, x1, worksite.z + hz, z1, "Drape");
                Sheet(x0, worksite.x - hx, worksite.z - hz, worksite.z + hz, "Drape");
                Sheet(worksite.x + hx, x1, worksite.z - hz, worksite.z + hz, "Drape");
            }

            // Drape skirts down the table sides (they also hide the table base).
            float skirt = 0.55f;
            Box(t, new Vector3(x0, top - skirt * 0.5f, table.center.z), new Vector3(0.01f, skirt, z1 - z0), drapeDark, "DrapeSide");
            Box(t, new Vector3(x1, top - skirt * 0.5f, table.center.z), new Vector3(0.01f, skirt, z1 - z0), drapeDark, "DrapeSide");
            Box(t, new Vector3(table.center.x, top - skirt * 0.5f, z0), new Vector3(x1 - x0, skirt, 0.01f), drapeDark, "DrapeEnd");
            Box(t, new Vector3(table.center.x, top - skirt * 0.5f, z1), new Vector3(x1 - x0, skirt, 0.01f), drapeDark, "DrapeEnd");

            // Body outline under the drape on the far half of the table (not over the window), and the head end.
            float headSign = HeadSign(table, trainee); // the head end is the table end away from the trainee
            float bodyStart = worksite.z + headSign * (hz + 0.05f);
            float bodyEnd = (headSign > 0f ? z1 : z0) - headSign * 0.35f;
            float len = Mathf.Abs(bodyEnd - bodyStart);
            if (len > 0.2f)
                Prim(PrimitiveType.Capsule, t, new Vector3(table.center.x, top + 0.005f, (bodyStart + bodyEnd) * 0.5f), Quaternion.Euler(90f, 0f, 0f),
                    new Vector3(Mathf.Min(0.36f, x1 - x0 - 0.15f), len * 0.5f, 0.09f), drape, "PatientBody");

            float barZ = (headSign > 0f ? z1 : z0) - headSign * 0.3f;
            Box(t, new Vector3(table.center.x, top + 0.45f, barZ), new Vector3(x1 - x0 + 0.1f, 0.03f, 0.03f), Lit(new Color(0.7f, 0.72f, 0.74f), 0.8f), "DrapeBar");
            Box(t, new Vector3(table.center.x, top + 0.23f, barZ), new Vector3(x1 - x0 + 0.1f, 0.44f, 0.01f), drape, "AnaesthesiaScreen");
            Prim(PrimitiveType.Sphere, t, new Vector3(table.center.x, top + 0.1f, barZ + headSign * 0.15f), Quaternion.identity, new Vector3(0.18f, 0.16f, 0.21f),
                Lit(new Color(0.25f, 0.45f, 0.62f), 0.1f), "PatientHeadCap");
        }

        // Patient monitor: dark screen with coloured traces (ECG green, SpO2 cyan, BP red, resp yellow).
        static void Monitor(Transform t, Vector3 pos, Quaternion rot, Material black, Material frame)
        {
            var m = new GameObject("VitalsMonitor").transform;
            m.SetParent(t, false);
            m.SetPositionAndRotation(pos, rot * Quaternion.Euler(0f, 180f, 0f));
            Prim(PrimitiveType.Cube, m, Vector3.zero, Quaternion.identity, new Vector3(0.5f, 0.36f, 0.05f), frame, "Bezel");
            Prim(PrimitiveType.Cube, m, new Vector3(0f, 0f, -0.026f), Quaternion.identity, new Vector3(0.46f, 0.32f, 0.002f), black, "Screen");
            var colours = new[] { new Color(0.2f, 1f, 0.35f), new Color(0.3f, 0.9f, 1f), new Color(1f, 0.3f, 0.3f), new Color(1f, 0.9f, 0.3f) };
            for (int row = 0; row < 4; row++)
            {
                var mat = Flat(colours[row]);
                float y = 0.11f - row * 0.07f;
                for (int k = 0; k < 12; k++)
                {
                    float h = row == 0 && k % 4 == 1 ? 0.04f : 0.006f + 0.008f * Mathf.Abs(Mathf.Sin(k * 1.3f + row));
                    Prim(PrimitiveType.Cube, m, new Vector3(-0.2f + k * 0.026f, y, -0.028f), Quaternion.identity, new Vector3(0.02f, h, 0.002f), mat, "Trace");
                }

                Prim(PrimitiveType.Cube, m, new Vector3(0.19f, y, -0.028f), Quaternion.identity, new Vector3(0.05f, 0.03f, 0.002f), mat, "Value");
            }
        }

        static void Strut(Transform t, Vector3 a, Vector3 b, float thickness, Material m)
        {
            var mid = (a + b) * 0.5f;
            var go = Prim(PrimitiveType.Cylinder, t, mid, Quaternion.FromToRotation(Vector3.up, b - a), new Vector3(thickness, (b - a).magnitude * 0.5f, thickness), m, "Arm");
            go.name = "LightArm";
        }

        static Vector3 Rot(Quaternion q, Vector3 size)
        {
            // Axis-aligned walls only (multiples of 90 degrees): swap x and z for the side walls.
            var r = q * Vector3.right;
            return Mathf.Abs(r.x) > 0.5f ? size : new Vector3(size.z, size.y, size.x);
        }

        static Material Lit(Color c, float smoothness)
        {
            if (standard == null) return Flat(c);
            var m = new Material(standard);
            m.SetColor("_Color", c);
            m.SetFloat("_Glossiness", smoothness);
            m.SetFloat("_Metallic", 0f);
            return m;
        }

        static Material Flat(Color c)
        {
            var m = new Material(unlit);
            m.SetColor("_Color", c);
            return m;
        }

        static Transform Box(Transform parent, Vector3 pos, Vector3 size, Material m, string name)
            => Prim(PrimitiveType.Cube, parent, pos, Quaternion.identity, size, m, name);

        static Transform Prim(PrimitiveType type, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Material m, string name)
        {
            var go = GameObject.CreatePrimitive(type);
            if (Application.isPlaying) Object.Destroy(go.GetComponent<Collider>());
            else Object.DestroyImmediate(go.GetComponent<Collider>()); // editor preview
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot); // the theatre root sits at the origin: local = world
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go.transform;
        }

        static void SetLayerAndShadows(Transform t)
        {
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
            {
                r.gameObject.layer = SteveVRRig.VRLayer;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            t.gameObject.layer = SteveVRRig.VRLayer;
        }
    }
}
