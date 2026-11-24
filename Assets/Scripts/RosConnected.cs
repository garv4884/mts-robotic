using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using RosSharp.RosBridgeClient;

public class RosConnected : MonoBehaviour
{
    private RosConnector rosConnector;
    private Image targetImage;

    void Start()
    {
        CacheReferences();
    }

    private void CacheReferences()
    {
        if (rosConnector == null)
        {
            var robot = GameObject.FindWithTag("ROBOT");
            if (robot != null)
                rosConnector = robot.GetComponent<RosConnector>();
            if (rosConnector == null)
            {
                var mgr = GameObject.Find("Manager");
                if (mgr != null)
                    rosConnector = mgr.GetComponent<RosConnector>();
            }
            if (rosConnector == null)
            {
                rosConnector = Object.FindAnyObjectByType<RosConnector>();
            }
        }

        if (targetImage == null)
        {
            var canvasObj = GameObject.Find("/Text/CanvasROS/ROSConnected");
            if (canvasObj != null)
                targetImage = canvasObj.GetComponent<Image>();
        }
    }

    void Update()
    {
        if (targetImage == null || rosConnector == null)
        {
            CacheReferences();
            if (targetImage == null) return;
        }

        bool isConnected = rosConnector != null && rosConnector.connected;
        targetImage.color = isConnected ? Color.green : Color.red;
    }
}
