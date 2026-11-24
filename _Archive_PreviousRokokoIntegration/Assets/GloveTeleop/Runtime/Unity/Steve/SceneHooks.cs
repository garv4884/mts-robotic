using System;
using System.Reflection;
using UnityEngine;

namespace GloveTeleop.Unity
{
    public sealed class UnityViewSource : IViewSource
    {
        readonly Transform transform;

        public UnityViewSource(Transform transform)
        {
            this.transform = transform;
        }

        public Transform Transform => transform;
        public bool IsValid => transform != null;
        public Quat ViewRotation => transform != null ? transform.rotation.ToCore() : Quat.Identity;

        // the camera the surgeon looks through, so pushing the hand right moves the tool right on screen
        public static UnityViewSource Find(string preferredName, SteveArmBinding cameraArm)
        {
            if (!string.IsNullOrEmpty(preferredName))
            {
                foreach (Camera c in UnityEngine.Object.FindObjectsOfType<Camera>(true))
                {
                    if (string.Equals(c.name, preferredName, StringComparison.OrdinalIgnoreCase)) return new UnityViewSource(c.transform);
                }
            }
            if (cameraArm != null && cameraArm.EndEffector != null && cameraArm.EndEffector.GetComponent<Camera>() != null)
            {
                return new UnityViewSource(cameraArm.EndEffector);
            }
            if (Camera.main != null) return new UnityViewSource(Camera.main.transform);
            Camera any = UnityEngine.Object.FindObjectOfType<Camera>();
            return new UnityViewSource(any != null ? any.transform : null);
        }
    }

    // steve's clutch foot pedal arrives over ros on the Manager object, honour it when it is there
    public sealed class StevePedals
    {
        Component clutch;
        FieldInfo pressed;
        bool searched;

        public bool Found => clutch != null;

        public void Reset()
        {
            searched = false;
            clutch = null;
            pressed = null;
        }

        public bool ClutchPressed(SteveDiscoverySettings s)
        {
            if (s == null || !s.useStevePedalClutch) return false;
            if (!searched)
            {
                searched = true;
                foreach (MonoBehaviour mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                {
                    if (mb == null || mb.GetType().Name != s.pedalClutchType) continue;
                    clutch = mb;
                    pressed = ReflectionFields.Find(mb.GetType(), "pressed");
                    break;
                }
            }
            if (clutch == null || pressed == null || pressed.FieldType != typeof(bool)) return false;
            return (bool)pressed.GetValue(clutch);
        }
    }
}
