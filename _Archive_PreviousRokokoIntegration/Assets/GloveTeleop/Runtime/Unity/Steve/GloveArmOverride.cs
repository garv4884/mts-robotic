using System;
using System.Collections.Generic;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // for an arm that does not follow steve's psmN_*_link naming, list its joints by hand here.
    // with no joints listed it just hides its subtree from auto discovery.
    [DisallowMultipleComponent]
    public sealed class GloveArmOverride : MonoBehaviour
    {
        [Serializable]
        public class JointSpec
        {
            public Transform transform;
            public ArmJointType type = ArmJointType.Revolute;
            public Vector3 axis = Vector3.up;
            [Tooltip("unity motion = sign * joint value. rosSharp revolute joints use -1, prismatic +1")]
            public float sign = -1f;
            [Tooltip("degrees for revolute, metres for prismatic")]
            public Vector2 limits = new Vector2(-180f, 180f);
            public bool readLimitsFromScene = true;
        }

        public string armId = "psm3";
        public string displayName = "";
        public ArmKind kind = ArmKind.Instrument;
        public List<JointSpec> joints = new List<JointSpec>();
        public Transform endEffector;
        public Component jawTarget;
        public string jawField = "jawPosition";
    }
}
