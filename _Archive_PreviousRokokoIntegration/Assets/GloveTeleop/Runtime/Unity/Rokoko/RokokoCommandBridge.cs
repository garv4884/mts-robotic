using Rokoko.CommandAPI;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // drives rokoko's own StudioCommandAPI component to run studio's glove calibration
    public sealed class RokokoCommandBridge
    {
        StudioCommandAPI api;

        public bool Calibrate(GameObject host, RokokoCommandSettings s)
        {
            if (host == null || s == null || !s.sendCalibrateToStudio) return false;
            if (api == null)
            {
                api = host.GetComponent<StudioCommandAPI>();
                if (api == null) api = host.AddComponent<StudioCommandAPI>();
            }
            api.ipAddress = s.ipAddress;
            api.port = s.port;
            api.apiKey = s.apiKey;
            api.deviceId = s.deviceId;
            api.countDownDelay = s.countdownSeconds;
            api.calibrationSkipSuit = true;
            api.calibrationSkipGloves = false;
            api.debug = s.verbose;
            api.CalibrateAll();
            return true;
        }
    }
}
