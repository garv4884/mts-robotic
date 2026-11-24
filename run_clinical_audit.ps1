$code = @'
var ctrl = UnityEngine.Object.FindAnyObjectByType<STEVE.Rokoko.RokokoPSMController>();
if (ctrl == null) return "No RokokoPSMController found";
var sb = new System.Text.StringBuilder();
sb.AppendLine($"Controller on: {ctrl.gameObject.name} (Active: {ctrl.rokokoModeActive})");
sb.AppendLine($"Scale: {ctrl.globalTranslationScale}, MaxReach: {ctrl.maxArmTravelRadius}m, RotSpeed: {ctrl.rotationFollowSpeed}, RotSens: {ctrl.rotationSensitivity}");
sb.AppendLine($"Clutched: {ctrl.isClutched}, Calibrating: {ctrl.calibrateKey}");
sb.AppendLine($"Arm Bindings ({ctrl.armBindings.Count}):");
foreach(var b in ctrl.armBindings) {
    string psm = b.psmRoot != null ? b.psmRoot.name : "null";
    string j1 = b.jawTransform1 != null ? b.jawTransform1.name : "null";
    string j2 = b.jawTransform2 != null ? b.jawTransform2.name : "null";
    sb.AppendLine($"  - Hand: {(b.isLeftHand ? "Left" : "Right")} -> {psm} (Slot: {b.targetSlot}, Scale: {b.translationScale}, Jaw1: {j1}, Jaw2: {j2})");
}
var proc = UnityEngine.Object.FindAnyObjectByType<STEVE.Rokoko.RokokoGloveInputProcessor>();
if (proc != null) {
    sb.AppendLine($"Processor: GripThresh={proc.gripThreshold}, PinchThresh={proc.pinchThreshold}, CurlSens={proc.curlSensitivity}, RotSmooth={proc.rotationSmoothing}");
}
var bridge = UnityEngine.Object.FindAnyObjectByType<RosSharp.RosBridgeClient.RokokoGrabProviderBridge>();
sb.AppendLine($"Grab Bridge: {(bridge != null ? "Active" : "None")}");
var sm = UnityEngine.Object.FindAnyObjectByType<Rokoko.StudioManager>();
if (sm != null) {
    sb.AppendLine($"StudioManager: Port={sm.receivePort}, LZ4={sm.useLZ4Compression}, StreamedPackets={Rokoko.Core.StudioReceiver.TotalPacketsReceived}");
}
return sb.ToString();
'@
unity cmd eval $code --result-only
