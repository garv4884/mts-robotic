// Copyright (c) 2022 Alberto Rota
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class RightPSMON : MonoBehaviour
{
    void Start()
    {
        
    }
    void Update()
    {
        GameObject textObj = GameObject.Find("/Text/CanvasROS/RightPSMON");
        if (textObj == null) return;
        var img = textObj.GetComponent<UnityEngine.UI.Image>();
        if (img == null) return;

        var robot = GameObject.FindWithTag("ROBOT");
        var manager = GameObject.Find("Manager");
        var pedalClutch = manager != null ? manager.GetComponent<RosSharp.RosBridgeClient.PedalClutchSubscriber>() : null;
        bool isClutched = pedalClutch != null && pedalClutch.pressed;

        if (isClutched)
        {
            img.color = Color.white;
            return;
        }

        if (robot != null)
        {
            var effortRight = robot.GetComponent<RosSharp.RosBridgeClient.EffortModeSubscriberRight>();
            if (effortRight != null)
            {
                if (effortRight.mode == "Effort") img.color = Color.green;
                else if (effortRight.mode == "Trajectory") img.color = new Color(254f / 255f, 184f / 255f, 107f / 255f, 1);
                else img.color = Color.red;
                return;
            }

            var effort = robot.GetComponent<RosSharp.RosBridgeClient.EffortModeSubscriber>();
            if (effort != null)
            {
                if (effort.mode == "Effort") img.color = Color.green;
                else if (effort.mode == "Trajectory") img.color = new Color(254f / 255f, 184f / 255f, 107f / 255f, 1);
                else img.color = Color.red;
                return;
            }
        }

        img.color = Color.red;
    }
}
