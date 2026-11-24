using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // one steve arm (psm or ecm) as the engine sees it
    public sealed class SteveArmBinding : IArmBinding
    {
        static readonly string[] TakeOverTypes = { "JointStateWriter", "StabilizeInsertionLink" };

        readonly Transform baseFrame;
        readonly Transform[] joints;
        readonly Component jawComponent;
        readonly FieldInfo jawField;
        readonly SteveDiscoverySettings settings;
        readonly List<Behaviour> disabled = new List<Behaviour>();

        public SteveArmBinding(string id, string displayName, ArmKind kind, Transform baseFrame, Transform[] joints,
            KinematicChain chain, Transform endEffector, Component jawComponent, FieldInfo jawField, SteveDiscoverySettings settings)
        {
            Id = id;
            DisplayName = displayName;
            Kind = kind;
            this.baseFrame = baseFrame;
            this.joints = joints;
            Chain = chain;
            EndEffector = endEffector;
            this.jawComponent = jawComponent;
            this.jawField = jawField;
            this.settings = settings ?? new SteveDiscoverySettings();
        }

        public string Id { get; internal set; }
        public string DisplayName { get; internal set; }
        public ArmKind Kind { get; }
        public KinematicChain Chain { get; }
        public Transform EndEffector { get; }
        public Transform BaseFrame => baseFrame;
        public IList<Transform> JointTransforms => joints;
        public Component JawComponent => jawComponent;
        public bool UnderControl { get; private set; }

        public bool IsAlive
        {
            get
            {
                if (baseFrame == null) return false;
                for (int i = 0; i < joints.Length; i++)
                {
                    if (joints[i] == null) return false;
                }
                return true;
            }
        }

        public RigidPose BasePose => UnityConversions.WorldPose(baseFrame);

        public void ReadJointValues(double[] q)
        {
            for (int i = 0; i < joints.Length; i++) q[i] = Chain[i].ReadValue(UnityConversions.LocalPose(joints[i]));
        }

        // rebuilt from the rest pose every time, so there is nothing to accumulate
        public void WriteJointValues(double[] q)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                RigidPose p = Chain[i].LocalPose(q[i]);
                joints[i].localPosition = p.position.ToUnity();
                joints[i].localRotation = p.rotation.ToUnity();
            }
        }

        public bool HasJaw => jawComponent != null && jawField != null;

        public double ReadJaw()
        {
            if (!HasJaw) return 0;
            object v = jawField.GetValue(jawComponent);
            return v is float ? (float)v : 0.0;
        }

        static System.Reflection.MethodInfo _setPSM1Rokoko;
        static System.Reflection.MethodInfo _setPSM2Rokoko;
        static bool _grabProviderSearched;

        static void SyncGrabProvider(string armId, double value)
        {
            if (!_grabProviderSearched)
            {
                _grabProviderSearched = true;
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("STEVE.Rokoko.RokokoGrabProvider");
                    if (t != null)
                    {
                        _setPSM1Rokoko = t.GetMethod("SetPSM1Rokoko", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        _setPSM2Rokoko = t.GetMethod("SetPSM2Rokoko", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        break;
                    }
                }
            }

            bool gripping = value <= -1.5;
            bool pinching = value <= -1.5;
            float closure = (float)System.Math.Max(0.0, System.Math.Min(1.0, (3.0 - value) / 4.5));
            object[] args = new object[] { closure, gripping, pinching };

            if (string.Equals(armId, "psm1", System.StringComparison.OrdinalIgnoreCase) && _setPSM1Rokoko != null)
            {
                _setPSM1Rokoko.Invoke(null, args);
            }
            else if (string.Equals(armId, "psm2", System.StringComparison.OrdinalIgnoreCase) && _setPSM2Rokoko != null)
            {
                _setPSM2Rokoko.Invoke(null, args);
            }
        }

        // steve's JawMapper and IsPinchable read this same field, so grabbing works unchanged
        public void WriteJaw(double value)
        {
            if (HasJaw) jawField.SetValue(jawComponent, (float)value);
            SyncGrabProvider(Id, value);
        }

        public void BeginControl()
        {
            disabled.Clear();
            UnderControl = true;
            foreach (Transform j in joints)
            {
                if (j == null) continue;
                foreach (Behaviour b in j.GetComponents<Behaviour>())
                {
                    if (b == null || !b.enabled || !ShouldTakeOver(b.GetType().Name)) continue;
                    b.enabled = false;
                    disabled.Add(b);
                }
            }
        }

        public void EndControl()
        {
            foreach (Behaviour b in disabled)
            {
                if (b != null) b.enabled = true;
            }
            disabled.Clear();
            UnderControl = false;
        }

        bool ShouldTakeOver(string typeName)
        {
            if (typeName == TakeOverTypes[0]) return settings.takeOverRosJointWriters;
            if (typeName == TakeOverTypes[1]) return settings.disableInsertionStabilizer;
            return false;
        }
    }
}
