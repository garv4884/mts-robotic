// How the trainee drives the robot in VR (like OramaVR Medical's Gloves / Controllers toggle).
//   Gloves      : Rokoko Smartgloves give wrist rotation + fingers (jaw); the wrist position comes from Quest hand
//                 tracking (or the Coil Pro when OramaVR asks for "coilpro"). Clutch: panel button.
//   Controllers : Quest controllers give position, rotation and jaw (trigger); grip button = clutch. No gloves.
//   Hands       : Quest hand tracking only: wrist pose, thumb-index pinch = jaw, thumb-middle pinch = clutch.
// Saved on the headset; a launch from OramaVR ("input=gloves|controllers") sets it for that session.

using UnityEngine;

namespace SteveVR
{
    public enum InputMode { Gloves = 0, Controllers = 1, Hands = 2 }

    public static class SteveInputMode
    {
        const string PrefKey = "STEVE.InputMode";

        public static InputMode Current
        {
            get
            {
                var request = OramaVR.SteveLink.SteveSession.Instance != null ? OramaVR.SteveLink.SteveSession.Instance.Request : null;
                if (request != null && !sessionOverrideUsed)
                {
                    sessionOverrideUsed = true;
                    if (request.input == "controllers") Set(InputMode.Controllers);
                    else if (request.input == "hands") Set(InputMode.Hands);
                    else if (request.input == "gloves" || request.input == "coilpro") Set(InputMode.Gloves);
                }

                return (InputMode)PlayerPrefs.GetInt(PrefKey, (int)InputMode.Controllers);
            }
        }

        static bool sessionOverrideUsed;

        /// <summary>Called when a new OramaVR session starts so its input choice applies again.</summary>
        public static void ResetSessionOverride() => sessionOverrideUsed = false;

        public static void Set(InputMode m)
        {
            PlayerPrefs.SetInt(PrefKey, (int)m);
            PlayerPrefs.Save();
            Changed?.Invoke(m);
        }

        public static InputMode Next()
        {
            var m = (InputMode)(((int)Current + 1) % 3);
            Set(m);
            return m;
        }

        public static event System.Action<InputMode> Changed;

        public static string Label(InputMode m) => m == InputMode.Gloves ? "Gloves" : m == InputMode.Controllers ? "Controllers" : "Hands";
    }
}
