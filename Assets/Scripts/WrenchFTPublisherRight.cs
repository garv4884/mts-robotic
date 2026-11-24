/*
© Siemens AG, 2017-2018
Author: Dr. Martin Bischoff (martin.bischoff@siemens.com)

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at
<http://www.apache.org/licenses/LICENSE-2.0>.
Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
*/

using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System;

namespace RosSharp.RosBridgeClient
{
    public class WrenchFTPublisherRight : UnityPublisher<MessageTypes.Geometry.Wrench>
    {
        public bool safetyOverride = false;
        private MessageTypes.Geometry.Wrench message;
        private MessageTypes.Geometry.Vector3 geometryPoint;
        private bool exiting = false;

        private void Awake()
        {
            InitializeMessage();
        }

        protected override void Start()
        {
            base.Start();
            InitializeMessage();
            if (message != null) Publish(message);
        }

        private void FixedUpdate()
        {
            UpdateMessage();
        }

        private void InitializeMessage()
        {
            if (message == null)
            {
                message = new MessageTypes.Geometry.Wrench();
                message.force = new MessageTypes.Geometry.Vector3();
                message.torque = new MessageTypes.Geometry.Vector3();
            }
        }
        private void UpdateMessage()
        {
            if (message == null || message.force == null || message.torque == null)
                InitializeMessage();

            Vector3 unityforce;
            Vector3 unitytorque;
            Vector3 rosforce = Vector3.zero;

            var robotGo = GameObject.FindWithTag("ROBOT");
            var sf = robotGo != null ? robotGo.GetComponent<SumForcesRL>() : null;

            if (sf != null) {
                unityforce = sf.totalForceRight*Global.assistance;
                unitytorque = sf.totalTorqueRight*Global.assistance;
            }else {
                unityforce = Vector3.zero;
                unitytorque = Vector3.zero;
            }

            var tipObj = GameObject.Find(Global.tooltip_path);
            Vector3 tip = tipObj != null ? tipObj.transform.position : Vector3.zero;
            // Global.Arrow(tip, tip+unityforce*0.3f, Color.blue);

            if (float.IsNaN(unityforce.x) || float.IsNaN(unityforce.y) || float.IsNaN(unityforce.z) ||
                float.IsInfinity(unityforce.x) || float.IsInfinity(unityforce.y) || float.IsInfinity(unityforce.z))
            {
                unityforce = Vector3.zero;
            }
            if (float.IsNaN(unitytorque.x) || float.IsNaN(unitytorque.y) || float.IsNaN(unitytorque.z) ||
                float.IsInfinity(unitytorque.x) || float.IsInfinity(unitytorque.y) || float.IsInfinity(unitytorque.z))
            {
                unitytorque = Vector3.zero;
            }

            if (!safetyOverride && (sf == null || sf.enabled)) {
                if (unityforce != Vector3.zero || unitytorque != Vector3.zero)
                {  
                    Vector3toMessage(unityforce.Unity2Ros(), message.force);
                    Vector3toMessage(unitytorque.Unity2Ros(), message.torque);
                    Publish(message);
                } else {
                    Vector3toMessage(Vector3.zero.Unity2Ros(), message.force);
                    Vector3toMessage(Vector3.zero.Unity2Ros(), message.torque);
                    Publish(message);
                }
            } else {
                Vector3toMessage(Vector3.zero.Unity2Ros(), message.force);
                Vector3toMessage(Vector3.zero.Unity2Ros(), message.torque);
                Publish(message);
            }
        }
        
        private void Vector3toMessage(Vector3 force, MessageTypes.Geometry.Vector3 geometryPoint)
        {
            geometryPoint.x = force.x;
            geometryPoint.y = force.y;
            geometryPoint.z = force.z;
        }
    }
}

