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
public class IsPinchableLocal : MonoBehaviour
{
    Material materialpinched;
    Material materialown;
    Material materialpinchable;
    Vector3 tool;
    Vector3 target;
    float d;
    float targetRadius; 
    public bool graphics = false;
    public Transform pincherObject;
    public bool restoreGravity = false;

    public bool pinched = false;
    public bool pinchable = false;

    void Start()
    {
        materialpinched = Resources.Load<Material>("Materials/Pinched");
        materialown = gameObject.GetComponent<Renderer>().sharedMaterial;
        materialpinchable = Resources.Load<Material>("Materials/Pinchable");
        //Disable the collider
        gameObject.GetComponent<SphereCollider>().enabled = false;
        gameObject.GetComponent<Rigidbody>().mass = 0.05f;
        // gameObject.GetComponent<Rigidbody>().useGravity = false;

        if (pincherObject == null) {
            var found = GameObject.Find(Global.tooltip_path);
            if (found != null) pincherObject = found.transform;
        }
    }

    void Update()
    {
        // Jaw state from JointJawSubscriber.jawPosition (ROS or SteveRokoko glove teleop).
        bool pinchingAction = false;
        if (pincherObject != null)
        {
            var jaw = pincherObject.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
            if (jaw != null && jaw.jawPosition < -1.5f) {
                pinchingAction = true;
            }
        }

        targetRadius = gameObject.GetComponent<SphereCollider>().radius*gameObject.transform.lossyScale.x;
        target = gameObject.transform.position;
        if (pincherObject != null) {
            tool = pincherObject.position;
            d = Vector3.Distance(target,tool);
        } else {
            d = float.MaxValue;
        }

        if (d < targetRadius) {
            pinchable = true;
            if (pinchingAction) {
                pinched = true;
            } else {
                pinched = false;
            }
        } else {
            pinchable = false;
        }

        if (!pinchingAction) {
            pinched = false;
        }
       
        if (graphics) {
            if (pincherObject != null) Global.Arrow(tool,target,Color.yellow);
        }

        if (pinched) {
            if (gameObject.transform.parent != null) {
                var parentRenderer = gameObject.transform.parent.gameObject.GetComponent<Renderer>();
                if (parentRenderer != null && parentRenderer.sharedMaterial != materialpinched) {
                    parentRenderer.sharedMaterial = materialpinched;
                }
                var joint = gameObject.transform.parent.gameObject.GetComponent<FixedJoint>();
                if (joint == null) {
                    joint = gameObject.transform.parent.gameObject.AddComponent<FixedJoint>();
                }
                if (pincherObject != null) {
                    joint.connectedBody = pincherObject.gameObject.GetComponent<Rigidbody>();
                }
            }
        } else {
            if (gameObject.transform.parent != null) {
                var joint = gameObject.transform.parent.gameObject.GetComponent<FixedJoint>();
                if (joint != null) {
                    if (Application.isPlaying)
                        Destroy(joint);
                    else
                        DestroyImmediate(joint);
                }
                var parentRb = gameObject.transform.parent.gameObject.GetComponent<Rigidbody>();
                if (parentRb != null) {
                    parentRb.useGravity = restoreGravity;
                }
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
    }
}
