using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // finds every arm in the loaded scenes by steve's link names, so a scene with psm3 (or more) just works.
    // a psm is {prefix}_yaw_link > _pitch_end_link > _main_insertion_link > _tool_roll_link > _tool_pitch_link > _tool_yaw_link,
    // the ecm is yaw, pitch_end and insertion with the eye camera as its tip. these are exactly the joints steve's
    // JointStateSubscriber drives from the dvrk console, so glove motion matches real robot motion.
    public static class SteveArmDiscovery
    {
        const string InsertionSuffix = "_main_insertion_link";

        enum Role
        {
            Yaw,
            Pitch,
            Insertion,
            Roll,
            WristPitch,
            WristYaw,
        }

        public static List<SteveArmBinding> Discover(IEnumerable<Transform> roots, SteveDiscoverySettings s, List<string> report)
        {
            s = s ?? new SteveDiscoverySettings();
            var found = new List<SteveArmBinding>();
            var claimed = new List<Transform>();
            var rootList = new List<Transform>();
            foreach (Transform r in roots)
            {
                if (r != null) rootList.Add(r);
            }

            foreach (Transform root in rootList)
            {
                foreach (GloveArmOverride o in root.GetComponentsInChildren<GloveArmOverride>(true))
                {
                    claimed.Add(o.transform);
                    SteveArmBinding manual = BuildManual(o, s, report);
                    if (manual != null) found.Add(manual);
                }
            }

            foreach (Transform root in rootList)
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.name.EndsWith(InsertionSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsClaimed(t, claimed)) continue;
                    string prefix = t.name.Substring(0, t.name.Length - InsertionSuffix.Length);
                    SteveArmBinding arm = BuildAuto(prefix, t, s, report);
                    if (arm != null) found.Add(arm);
                }
            }

            MakeIdsUnique(found);
            found.Sort(CompareArms);
            if (report != null)
            {
                foreach (SteveArmBinding a in found) report.Add(Describe(a));
            }
            return found;
        }

        public static string Describe(SteveArmBinding a)
        {
            var parts = new List<string>();
            for (int i = 0; i < a.Chain.Count; i++)
            {
                JointModel j = a.Chain[i];
                bool revolute = j.type == ArmJointType.Revolute;
                double scale = revolute ? MathUtil.Rad2Deg : 1.0;
                parts.Add(string.Format("{0} [{1:0.###}, {2:0.###}]{3}", j.name, j.lower * scale, j.upper * scale, revolute ? "deg" : "m"));
            }
            return string.Format("{0} ({1}{2}): {3}", a.Id, a.Kind, a.HasJaw ? ", jaw" : "", string.Join(", ", parts.ToArray()));
        }

        static bool IsClaimed(Transform t, List<Transform> claimed)
        {
            foreach (Transform c in claimed)
            {
                if (c != null && t.IsChildOf(c)) return true;
            }
            return false;
        }

        static SteveArmBinding BuildAuto(string prefix, Transform insertion, SteveDiscoverySettings s, List<string> report)
        {
            Transform yaw = FindAncestor(insertion, prefix + "_yaw_link");
            Transform pitch = FindAncestor(insertion, prefix + "_pitch_end_link");
            if (yaw == null || pitch == null || yaw.parent == null || !pitch.IsChildOf(yaw))
            {
                Add(report, "skipped " + insertion.name + ": no " + prefix + "_yaw_link / _pitch_end_link above it");
                return null;
            }

            Transform roll = FindDescendant(insertion, prefix + "_tool_roll_link");
            bool camera = IsCameraPrefix(prefix, s) || roll == null;
            var transforms = new List<Transform> { yaw, pitch, insertion };
            var roles = new List<Role> { Role.Yaw, Role.Pitch, Role.Insertion };
            Transform ee;
            RigidPose eeOffset;

            if (!camera)
            {
                Transform wristPitch = FindDescendant(roll, prefix + "_tool_pitch_link");
                Transform wristYaw = wristPitch != null ? FindDescendant(wristPitch, prefix + "_tool_yaw_link") : null;
                if (wristPitch == null || wristYaw == null)
                {
                    Add(report, "skipped " + prefix + ": wrist links missing under " + roll.name);
                    return null;
                }
                transforms.Add(roll);
                transforms.Add(wristPitch);
                transforms.Add(wristYaw);
                roles.Add(Role.Roll);
                roles.Add(Role.WristPitch);
                roles.Add(Role.WristYaw);
                eeOffset = InstrumentTip(prefix, wristYaw, out ee);
            }
            else
            {
                ee = FindCamera(insertion, s.viewCameraName);
                if (ee == null) ee = FindDescendant(insertion, prefix + "_end_link");
                if (ee == null) ee = insertion;
                eeOffset = UnityConversions.RelativePose(insertion, ee);
            }

            var models = new List<JointModel>();
            for (int i = 0; i < transforms.Count; i++)
            {
                models.Add(BuildJoint(transforms[i], i == 0 ? null : transforms[i - 1], roles[i], camera, s));
            }

            Transform last = transforms[transforms.Count - 1];
            if (!UnityConversions.PathIsUniform(yaw.parent, last) || !UnityConversions.PathIsUniform(last, ee))
            {
                Add(report, "warning " + prefix + ": non uniform scale on the arm, tip positions may be off");
            }

            Component jaw = null;
            FieldInfo jawField = null;
            if (!camera)
            {
                jaw = ReflectionFields.FindComponentInChildren(insertion, s.jawComponentType);
                if (jaw == null) jaw = ReflectionFields.FindComponentInChildren(yaw.parent, s.jawComponentType);
                jawField = jaw != null ? ReflectionFields.Find(jaw.GetType(), s.jawFieldName) : null;
                if (jawField != null && jawField.FieldType != typeof(float)) jawField = null;
                if (jawField == null)
                {
                    jaw = null;
                    Add(report, "warning " + prefix + ": no " + s.jawComponentType + "." + s.jawFieldName + " found, jaw will not move");
                }
            }

            var chain = new KinematicChain(models, eeOffset);
            return new SteveArmBinding(prefix, prefix.ToUpperInvariant(), camera ? ArmKind.Camera : ArmKind.Instrument,
                yaw.parent, transforms.ToArray(), chain, ee, jaw, jawField, s);
        }

        static RigidPose InstrumentTip(string prefix, Transform wristYaw, out Transform ee)
        {
            Transform tip1 = FindDescendant(wristYaw, prefix + "_gripper1_tip");
            Transform tip2 = FindDescendant(wristYaw, prefix + "_gripper2_tip");
            if (tip1 != null && tip2 != null)
            {
                Vec3 a = UnityConversions.RelativePose(wristYaw, tip1).position;
                Vec3 b = UnityConversions.RelativePose(wristYaw, tip2).position;
                ee = tip2;
                return new RigidPose((a + b) * 0.5, Quat.Identity, 1.0);
            }
            Transform tip = FindDescendantStartingWith(wristYaw, "PSM_TIP");
            if (tip != null)
            {
                ee = tip;
                return new RigidPose(UnityConversions.RelativePose(wristYaw, tip).position, Quat.Identity, 1.0);
            }
            ee = wristYaw;
            return RigidPose.Identity;
        }

        static JointModel BuildJoint(Transform t, Transform previous, Role role, bool cameraArm, SteveDiscoverySettings s)
        {
            var j = new JointModel { name = t.name };
            if (role == Role.Insertion)
            {
                var cj = t.GetComponent<ConfigurableJoint>();
                j.type = ArmJointType.Prismatic;
                j.axis = AxisOrUp(cj != null ? cj.axis : Vector3.up);
                j.sign = 1.0;
                j.maxVelocity = s.prismaticMaxVelocity;
            }
            else
            {
                var hinge = t.GetComponent<HingeJoint>();
                j.type = ArmJointType.Revolute;
                j.axis = AxisOrUp(hinge != null ? hinge.axis : Vector3.up);
                // rosSharp turns q into AngleAxis(-q, axis), keep the same convention so values match ros
                j.sign = -1.0;
                j.maxVelocity = s.revoluteMaxVelocity;
            }

            DefaultLimits(role, cameraArm, out j.lower, out j.upper);
            if (s.readJointLimitsFromScene)
            {
                double lo, hi;
                if (TryReadLimits(t, j.type, j.sign, out lo, out hi))
                {
                    j.lower = lo;
                    j.upper = hi;
                }
            }

            j.restLocal = UnityConversions.LocalPose(t);
            j.fromPrevious = previous == null ? RigidPose.Identity : UnityConversions.RelativePose(previous, t.parent);
            return j;
        }

        static Vec3 AxisOrUp(Vector3 axis) => axis.sqrMagnitude > 1e-8f ? axis.normalized.ToCore() : Vec3.Up;

        // the dvrk limits, used when the scene has no limit managers
        static void DefaultLimits(Role role, bool cameraArm, out double lower, out double upper)
        {
            const double d = MathUtil.Deg2Rad;
            switch (role)
            {
                case Role.Yaw:
                    lower = cameraArm ? -91.4 * d : -91.96 * d;
                    upper = cameraArm ? 90.6 * d : 91.64 * d;
                    break;
                case Role.Pitch:
                    lower = cameraArm ? -44.9 * d : -53.6 * d;
                    upper = cameraArm ? 66.3 * d : 54.0 * d;
                    break;
                case Role.Insertion:
                    lower = 0;
                    upper = cameraArm ? 0.254 : 0.24;
                    break;
                case Role.Roll:
                    lower = -Math.PI;
                    upper = Math.PI;
                    break;
                default:
                    lower = -90 * d;
                    upper = 90 * d;
                    break;
            }
        }

        // rosSharp keeps limits on HingeJointLimitsManager (unity hinge degrees) and PrismaticJointLimitsManager (metres)
        static bool TryReadLimits(Transform t, ArmJointType type, double sign, out double lower, out double upper)
        {
            lower = upper = 0;
            if (type == ArmJointType.Revolute)
            {
                Component m = ReflectionFields.FindComponent(t.gameObject, "HingeJointLimitsManager");
                float mn, mx;
                if (m != null && ReflectionFields.TryGetFloat(m, "LargeAngleLimitMin", out mn) &&
                    ReflectionFields.TryGetFloat(m, "LargeAngleLimitMax", out mx) && mx > mn)
                {
                    double a = mn * MathUtil.Deg2Rad / sign;
                    double b = mx * MathUtil.Deg2Rad / sign;
                    lower = Math.Min(a, b);
                    upper = Math.Max(a, b);
                    return true;
                }
                var hinge = t.GetComponent<HingeJoint>();
                if (hinge != null && hinge.useLimits && hinge.limits.max > hinge.limits.min)
                {
                    double a = hinge.limits.min * MathUtil.Deg2Rad / sign;
                    double b = hinge.limits.max * MathUtil.Deg2Rad / sign;
                    lower = Math.Min(a, b);
                    upper = Math.Max(a, b);
                    return true;
                }
                return false;
            }

            Component p = ReflectionFields.FindComponent(t.gameObject, "PrismaticJointLimitsManager");
            float pmin, pmax;
            if (p != null && ReflectionFields.TryGetFloat(p, "PositionLimitMin", out pmin) &&
                ReflectionFields.TryGetFloat(p, "PositionLimitMax", out pmax) && pmax > pmin)
            {
                double a = pmin / sign;
                double b = pmax / sign;
                lower = Math.Min(a, b);
                upper = Math.Max(a, b);
                return true;
            }
            return false;
        }

        static SteveArmBinding BuildManual(GloveArmOverride o, SteveDiscoverySettings s, List<string> report)
        {
            if (o.joints == null || o.joints.Count == 0) return null;
            var transforms = new List<Transform>();
            var models = new List<JointModel>();
            Transform previous = null;
            foreach (GloveArmOverride.JointSpec spec in o.joints)
            {
                if (spec == null || spec.transform == null)
                {
                    Add(report, "skipped override " + o.armId + ": a joint transform is empty");
                    return null;
                }
                if (previous != null && !spec.transform.IsChildOf(previous))
                {
                    Add(report, "skipped override " + o.armId + ": " + spec.transform.name + " is not under " + previous.name);
                    return null;
                }
                bool revolute = spec.type == ArmJointType.Revolute;
                var j = new JointModel
                {
                    name = spec.transform.name,
                    type = spec.type,
                    axis = AxisOrUp(spec.axis),
                    sign = Mathf.Approximately(spec.sign, 0f) ? 1.0 : spec.sign,
                    maxVelocity = revolute ? s.revoluteMaxVelocity : s.prismaticMaxVelocity,
                    lower = revolute ? spec.limits.x * MathUtil.Deg2Rad : spec.limits.x,
                    upper = revolute ? spec.limits.y * MathUtil.Deg2Rad : spec.limits.y,
                };
                double lo, hi;
                if (spec.readLimitsFromScene && TryReadLimits(spec.transform, spec.type, j.sign, out lo, out hi))
                {
                    j.lower = lo;
                    j.upper = hi;
                }
                j.restLocal = UnityConversions.LocalPose(spec.transform);
                j.fromPrevious = previous == null ? RigidPose.Identity : UnityConversions.RelativePose(previous, spec.transform.parent);
                models.Add(j);
                transforms.Add(spec.transform);
                previous = spec.transform;
            }

            Transform baseFrame = transforms[0].parent;
            if (baseFrame == null)
            {
                Add(report, "skipped override " + o.armId + ": first joint needs a parent");
                return null;
            }
            Transform ee = o.endEffector != null && o.endEffector.IsChildOf(previous) ? o.endEffector : previous;
            var chain = new KinematicChain(models, UnityConversions.RelativePose(previous, ee));

            Component jaw = o.jawTarget;
            FieldInfo field = jaw != null ? ReflectionFields.Find(jaw.GetType(), o.jawField) : null;
            if (field != null && field.FieldType != typeof(float)) field = null;
            if (field == null) jaw = null;

            string id = string.IsNullOrEmpty(o.armId) ? o.name : o.armId;
            string display = string.IsNullOrEmpty(o.displayName) ? id.ToUpperInvariant() : o.displayName;
            return new SteveArmBinding(id, display, o.kind, baseFrame, transforms.ToArray(), chain, ee, jaw, field, s);
        }

        static void MakeIdsUnique(List<SteveArmBinding> arms)
        {
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (SteveArmBinding a in arms)
            {
                int n;
                if (!seen.TryGetValue(a.Id, out n))
                {
                    seen[a.Id] = 1;
                    continue;
                }
                n++;
                seen[a.Id] = n;
                a.Id = a.Id + "#" + n;
                a.DisplayName = a.DisplayName + " #" + n;
            }
        }

        static int CompareArms(SteveArmBinding a, SteveArmBinding b)
        {
            if (a.Kind != b.Kind) return a.Kind == ArmKind.Instrument ? -1 : 1;
            return NaturalCompare(a.Id, b.Id);
        }

        // psm2 before psm10
        public static int NaturalCompare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                    continue;
                }
                int cc = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                if (cc != 0) return cc;
                i++;
                j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        static bool IsCameraPrefix(string prefix, SteveDiscoverySettings s)
        {
            if (s.cameraArmPrefixes == null) return false;
            foreach (string p in s.cameraArmPrefixes)
            {
                if (!string.IsNullOrEmpty(p) && prefix.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static Transform FindAncestor(Transform t, string name)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
            {
                if (string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }

        static Transform FindDescendant(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != root && string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            }
            return null;
        }

        static Transform FindDescendantStartingWith(Transform root, string prefix)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != root && t.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return t;
            }
            return null;
        }

        static Transform FindCamera(Transform root, string preferredName)
        {
            Camera first = null;
            foreach (Camera c in root.GetComponentsInChildren<Camera>(true))
            {
                if (!string.IsNullOrEmpty(preferredName) && string.Equals(c.name, preferredName, StringComparison.OrdinalIgnoreCase)) return c.transform;
                if (first == null) first = c;
            }
            return first != null ? first.transform : null;
        }

        static void Add(List<string> report, string line)
        {
            if (report != null) report.Add(line);
        }
    }
}
