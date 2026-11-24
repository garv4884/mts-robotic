using System;
using System.IO;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // hand calibration and operator heading survive scene loads and restarts
    public static class CalibrationStore
    {
        [Serializable]
        class Stored
        {
            public int version = 1;
            public HandShapeCalibration left;
            public HandShapeCalibration right;
            public bool hasOperatorYaw;
            public double operatorYawDegrees;
        }

        public static string FilePath => Path.Combine(Application.persistentDataPath, "glove_teleop_calibration.json");

        public static void Save(TeleopEngine engine)
        {
            try
            {
                var s = new Stored
                {
                    left = engine.GetCalibration(HandSide.Left),
                    right = engine.GetCalibration(HandSide.Right),
                    hasOperatorYaw = true,
                    operatorYawDegrees = OperatorFrame.YawDegrees(engine.OperatorRotation),
                };
                File.WriteAllText(FilePath, JsonUtility.ToJson(s, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("GloveTeleop: could not save calibration: " + e.Message);
            }
        }

        public static bool Load(TeleopEngine engine)
        {
            try
            {
                if (!File.Exists(FilePath)) return false;
                var s = JsonUtility.FromJson<Stored>(File.ReadAllText(FilePath));
                if (s == null) return false;
                if (s.left != null && s.left.IsWellFormed) engine.SetCalibration(HandSide.Left, s.left);
                if (s.right != null && s.right.IsWellFormed) engine.SetCalibration(HandSide.Right, s.right);
                if (s.hasOperatorYaw) engine.OperatorRotation = OperatorFrame.FromYawDegrees(s.operatorYawDegrees);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("GloveTeleop: could not load calibration: " + e.Message);
                return false;
            }
        }

        public static void Delete()
        {
            try
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("GloveTeleop: could not delete calibration: " + e.Message);
            }
        }
    }
}
