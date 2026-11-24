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

[ExecuteInEditMode,RequireComponent(typeof(SphereCollider)),RequireComponent(typeof(Rigidbody))]
// ,RequireComponent(typeof(FixedJoint))]
public class IsPinchableDuoLocal : MonoBehaviour
{
    Material materialpinched;
    Material materialown;
    Material materialpinchable;
    Material materialswitchable;
    Vector3 tool;
    Vector3 tool2;
    Vector3 target;
    float d;
    float d2;
    float targetRadius; 
    public bool graphics = false;
    public int whopinched = 0;
    public int whopinchable = 0;
    public Transform pincherObject;
    public Transform pincherObject2;
    public bool restoreGravity = false;

    public bool pinched = false;
    bool pinchable = false;

    void Start()
    {
        materialpinched = Resources.Load<Material>("Materials/Pinched");
        materialown = gameObject.GetComponent<Renderer>().sharedMaterial;
        materialpinchable = Resources.Load<Material>("Materials/Pinchable");
        materialswitchable = Resources.Load<Material>("Materials/Switchable");
        //Disable the collider
        gameObject.GetComponent<SphereCollider>().enabled = false;
        gameObject.GetComponent<Rigidbody>().mass = 0.05f;
        gameObject.GetComponent<Rigidbody>().useGravity = false;

        
        if (pincherObject == null) {
            var found1 = GameObject.Find(Global.tooltip_path);
            if (found1 != null) pincherObject = found1.transform;
        }
        
        if (pincherObject2 == null) {
            var found2 = GameObject.Find(Global.tooltip_path2);
            if (found2 != null) pincherObject2 = found2.transform;
        }
    }

    void Update()
    {
        // Jaw state from JointJawSubscriber.jawPosition (ROS or SteveRokoko glove teleop).
        bool pinchingAction = false;
        bool pinchingAction2 = false;
        bool pinched1 = false;
        bool pinched2 = false;
        bool pinchable1 = false;
        bool pinchable2 = false;

        if (pincherObject != null)
        {
            var jaw = pincherObject.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
            if (jaw != null && jaw.jawPosition < -1.5f) pinchingAction = true;
        }
        if (pincherObject2 != null)
        {
            var jaw = pincherObject2.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
            if (jaw != null && jaw.jawPosition < -1.5f) pinchingAction2 = true;
        }

        targetRadius = gameObject.GetComponent<SphereCollider>().radius*gameObject.transform.lossyScale.x;
        target = gameObject.transform.position;
        if (pincherObject != null) {
            tool = pincherObject.position;
            d = Vector3.Distance(target, tool);
        } else {
            d = float.MaxValue;
        }

        if (pincherObject2 != null) {
            tool2 = pincherObject2.position;
            d2 = Vector3.Distance(target, tool2);
        } else {
            d2 = float.MaxValue;
        }

        if (d < targetRadius) {
            pinchable1 = true;
            whopinchable = 1;
            if (pinchingAction && !pinchingAction2) {
                pinched1 = true;
                whopinched = 1;
            } else {
                whopinched = 0;
                pinched1 = false;
            }
        } else {
            pinchable1 = false;
            whopinchable = 0;
        }

        
        if (d2 < targetRadius) {
            pinchable2 = true;
            whopinchable = 2;
            if (pinchingAction2 && !pinchingAction) {
                pinched2 = true;
                whopinched = 2;
            } else {
                // whopinched = 0;
                pinched2 = false;
            }
        } else {
            pinchable2 = false;
            // whopinchable = 0;
        }

        if (!pinchingAction) pinched1 = false;
        if (!pinchingAction2) pinched2 = false;

        pinchable = pinchable1 || pinchable2;
        pinched = pinched1 || pinched2;

        if (graphics) {
            if (pincherObject != null) Global.Arrow(tool,target,Color.yellow);
            if (pincherObject2 != null) Global.Arrow(tool2,target,Color.yellow);
        }

        if (pinched) {
            if (gameObject.GetComponent<Renderer>().sharedMaterial != materialpinched) {
                gameObject.GetComponent<Renderer>().sharedMaterial = materialpinched;
            }
            var joint = gameObject.GetComponent<FixedJoint>();
            if (joint == null) {
                joint = gameObject.AddComponent<FixedJoint>();
            }
            if (whopinched == 1 && pincherObject != null) {
                joint.connectedBody = pincherObject.gameObject.GetComponent<Rigidbody>();
            } else if (whopinched == 2 && pincherObject2 != null) {
                joint.connectedBody = pincherObject2.gameObject.GetComponent<Rigidbody>();
            }
        } else {
            whopinched = 0;
            var joint = gameObject.GetComponent<FixedJoint>();
            if (joint != null) {
                if (Application.isPlaying)
                    Destroy(joint);
                else
                    DestroyImmediate(joint);
            }
            // gameObject.GetComponent<FixedJoint>().connectedBody = null;
            if (restoreGravity) {
                gameObject.GetComponent<Rigidbody>().useGravity = true;
            }else{
                gameObject.GetComponent<Rigidbody>().useGravity = false;
            }

        }
        if (pinchable && !pinched) {
            gameObject.GetComponent<Renderer>().sharedMaterial = materialpinchable;
        }
        if (!pinchable && !pinched) {
            
            if (gameObject.GetComponent<Renderer>().sharedMaterial != materialown) {
                gameObject.GetComponent<Renderer>().sharedMaterial = materialown;
            }
        }
        if (d < targetRadius && d2 < targetRadius) {
            gameObject.GetComponent<Renderer>().sharedMaterial = materialswitchable;
        }
    }
}
