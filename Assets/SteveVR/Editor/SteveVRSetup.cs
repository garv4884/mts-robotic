// One-click Quest setup for STEVE (VR without MAGES): menu STEVE > VR.
//   Configure Quest (OpenXR): Android gets the OpenXR loader (initialised on start) with the Meta Quest feature,
//     hand tracking (XR Hands + Meta aim) and the Quest controller / hand interaction profiles; single-pass
//     instanced (multiview) rendering; IL2CPP ARM64, min API 32, package id com.oramavr.steve.
//     Standalone stays without an XR loader, so desktop STEVE (dual displays, dVRK) is unchanged.
//   Switch build target to Android: separate, because it reimports the project.
// See OramaVRMedical/Docs/Level3-STEVE-Integration.md.

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace SteveVR.EditorTools
{
    public static class SteveVRSetup
    {
        const string PackageId = "com.oramavr.steve";

        static readonly HashSet<string> AndroidFeatures = new HashSet<string>
        {
            "MetaQuestFeature",                     // Meta Quest support (required)
            "HandTracking",                         // XR Hands joints
            "MetaHandTrackingAim",                  // pinch strength / aim
            "OculusTouchControllerProfile",
            "MetaQuestTouchPlusControllerProfile",
            "MetaQuestTouchProControllerProfile",
            "HandInteractionProfile",
        };

        [MenuItem("STEVE/VR/Configure Quest (OpenXR)")]
        public static void Configure()
        {
            var log = new List<string>();

            // XR Management: OpenXR loader for Android, initialised on start.
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
                log.Add("created XR general settings");
            }

            if (!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            var android = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            android.InitManagerOnStart = true;
            bool assigned = XRPackageMetadataStore.AssignLoader(android.AssignedSettings, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android);
            log.Add("Android OpenXR loader: " + (assigned ? "assigned" : "already assigned / failed (check Project Settings > XR Plug-in Management)"));
            EditorUtility.SetDirty(perTarget);

            // OpenXR features and render mode for Android.
            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (openxr != null)
            {
                foreach (var f in openxr.GetFeatures())
                {
                    if (f == null || !AndroidFeatures.Contains(f.GetType().Name)) continue;
                    if (!f.enabled) { f.enabled = true; log.Add("enabled " + f.GetType().Name); }
                    EditorUtility.SetDirty(f);
                }

                openxr.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
                // Meta's recommendation: wait for the frame before polling input, so the instruments follow the hands
                // with the freshest controller / hand pose (lower motion-to-photon latency for teleoperation).
                openxr.latencyOptimization = OpenXRSettings.LatencyOptimization.PrioritizeInputPolling;
                EditorUtility.SetDirty(openxr);
            }
            else log.Add("OpenXR settings for Android not found: open Project Settings > XR Plug-in Management > OpenXR once and run this again");

            // Player settings for Quest.
            var target = NamedBuildTarget.Android;
            string id = PlayerSettings.GetApplicationIdentifier(target);
            if (string.IsNullOrEmpty(id) || id.Contains("DefaultCompany"))
            {
                PlayerSettings.SetApplicationIdentifier(target, PackageId);
                log.Add("package id " + PackageId);
            }

            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            if (PlayerSettings.Android.minSdkVersion < AndroidSdkVersions.AndroidApiLevel32)
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.productName = "STEVE Robotic Console";
            // Rokoko gloves stream over UDP (System.Net sockets). "Auto" internet access may leave the INTERNET
            // permission out of the manifest, and then the sockets fail silently on the headset.
            PlayerSettings.Android.forceInternetPermission = true;
            // STEVE keeps Gamma colour space (desktop look unchanged); OpenXR refuses Gamma with OpenGLES
            // ("Gamma Color Space is not supported when using OpenGLES"), so Android renders with Vulkan only.
            if (PlayerSettings.colorSpace == ColorSpace.Gamma)
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.Vulkan });
                log.Add("Android graphics API: Vulkan only (Gamma colour space)");
            }

            EnsureAlwaysIncludedShaders(log);

            AssetDatabase.SaveAssets();
            Debug.Log("[SteveVR] Quest setup:\n  " + string.Join("\n  ", log));
        }

        // Unity's default "Always Included Shaders". With the list empty, UI/Default (every uGUI Image and Text)
        // was left out of the Quest build whenever no saved material used it, so all UI rendered pink.
        static readonly string[] AlwaysIncluded =
        {
            "Legacy Shaders/Diffuse", "Hidden/CubeBlur", "Hidden/CubeCopy", "Hidden/CubeBlend",
            "Sprites/Default", "UI/Default", "UI/DefaultETC1",
        };

        static void EnsureAlwaysIncludedShaders(List<string> log)
        {
            var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gs.Length == 0) return;
            var so = new SerializedObject(gs[0]);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            var have = new HashSet<Object>();
            for (int i = 0; i < list.arraySize; i++) have.Add(list.GetArrayElementAtIndex(i).objectReferenceValue);
            foreach (var name in AlwaysIncluded)
            {
                var shader = Shader.Find(name);
                if (shader == null || have.Contains(shader)) continue;
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                log.Add("always included shader: " + name);
            }

            var sprites = so.FindProperty("m_SpritesDefaultMaterial");
            if (sprites.objectReferenceValue == null)
                sprites.objectReferenceValue = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
            so.ApplyModifiedProperties();
        }

        [MenuItem("STEVE/VR/Switch build target to Android")]
        public static void SwitchToAndroid()
        {
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android) return;
            if (!EditorUtility.DisplayDialog("STEVE VR", "Switch the active build target to Android? This reimports the project.", "Switch", "Cancel")) return;
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
        }
    }
}
