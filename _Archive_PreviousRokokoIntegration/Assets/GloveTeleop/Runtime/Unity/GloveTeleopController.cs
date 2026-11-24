using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GloveTeleop.Unity
{
    // runs before steve's own Update scripts so IsPinchable, TipTransform and the tasks see this frame's pose
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class GloveTeleopController : MonoBehaviour
    {
        public GloveTeleopSettingsAsset settingsAsset;

        public static GloveTeleopController Instance { get; private set; }

        public TeleopEngine Engine { get; private set; }
        public RokokoLiveStream Stream { get; private set; }
        public GloveTeleopSettingsAsset Settings => settings;
        public IList<SteveArmBinding> Arms => arms;
        public UnityViewSource View => view;
        public IList<string> DiscoveryReport => report;
        public KeyboardMouseInput Input => input;
        public bool HudVisible { get; set; }
        public double StudioCalibrationAt => pendingOpenCalibrationAt;
        public event System.Action<TeleopCommands> BeforeStep;

        readonly List<SteveArmBinding> arms = new List<SteveArmBinding>();
        readonly List<string> report = new List<string>();
        readonly List<ReceivedFrame> frames = new List<ReceivedFrame>();
        readonly HandSample leftSample = new HandSample();
        readonly HandSample rightSample = new HandSample();
        readonly TeleopCommands commands = new TeleopCommands();
        readonly KeyboardMouseInput input = new KeyboardMouseInput();
        readonly StevePedals pedals = new StevePedals();
        readonly RokokoCommandBridge studioCommands = new RokokoCommandBridge();
        readonly string[] pendingAssign = new string[2];

        GloveTeleopSettingsAsset settings;
        UnityViewSource view;
        bool rediscover = true;
        bool calibrationDirty;
        bool pendingHomeOnStart = true;
        double pendingOpenCalibrationAt = double.NaN;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            settings = settingsAsset != null ? settingsAsset : GloveTeleopSettingsAsset.LoadOrDefault();
            if (settings.keepAcrossScenes && transform.parent == null) DontDestroyOnLoad(gameObject);
            HudVisible = settings.showHud;

            Engine = new TeleopEngine(settings.CloneTeleop());
            if (settings.persistCalibration) CalibrationStore.Load(Engine);
            Engine.CalibrationChanged += () => calibrationDirty = true;

            Stream = new RokokoLiveStream(settings.rokoko, () => MonotonicClock.Now);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Shutdown();
            Instance = null;
        }

        void OnApplicationQuit() => Shutdown();

        void OnEnable()
        {
            if (Engine != null) Engine.Enabled = true;
        }

        void OnDisable()
        {
            if (Engine != null) Engine.Shutdown();
        }

        void Shutdown()
        {
            if (Engine != null) Engine.Shutdown();
            if (Stream != null) Stream.Dispose();
            if (calibrationDirty && Engine != null && settings.persistCalibration) CalibrationStore.Save(Engine);
            calibrationDirty = false;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            rediscover = true;
            pendingHomeOnStart = true;
            pedals.Reset();
            if (Stream != null) Stream.OnSceneChanged();
        }

        public void Rediscover()
        {
            report.Clear();
            var roots = new List<Transform>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (GameObject go in s.GetRootGameObjects()) roots.Add(go.transform);
            }

            arms.Clear();
            arms.AddRange(SteveArmDiscovery.Discover(roots, settings.steve, report));
            var bindings = new List<IArmBinding>();
            SteveArmBinding cameraArm = null;
            foreach (SteveArmBinding a in arms)
            {
                bindings.Add(a);
                if (a.Kind == ArmKind.Camera && cameraArm == null) cameraArm = a;
            }
            Engine.SetArms(bindings);
            view = UnityViewSource.Find(settings.steve.viewCameraName, cameraArm);
            Engine.SetView(view);

            if (arms.Count == 0) Debug.Log("GloveTeleop: no steve arms in this scene");
            else Debug.Log("GloveTeleop: arms found\n" + string.Join("\n", report.ToArray()));
        }

        // hud buttons go through here so they land in the same frame's commands
        public void RequestAssign(HandSide side, string armId) => pendingAssign[(int)side] = armId;

        void Update()
        {
            if (Engine == null) return;
            if (rediscover || AnyArmDead())
            {
                rediscover = false;
                Rediscover();
            }

            commands.Clear();

            double now = MonotonicClock.Now;
            Stream.Update();
            frames.Clear();
            Stream.Drain(frames);
            foreach (ReceivedFrame f in frames) Push(f);

            bool isHybrid = settings != null && settings.teleop.EffectiveTranslation == TranslationSource.Hybrid;
            input.Read(settings.keys, commands, Time.unscaledDeltaTime, isHybrid);
            if (input.ToggleHudPressed) HudVisible = !HudVisible;
            commands.clutchHeld |= pedals.ClutchPressed(settings.steve);
            for (int s = 0; s < 2; s++)
            {
                commands.assignArm[s] = pendingAssign[s];
                pendingAssign[s] = null;
            }

            // Auto-home arms into surgical workspace on first frame with discovered arms
            if (pendingHomeOnStart && arms.Count > 0)
            {
                pendingHomeOnStart = false;
                commands.home = true;
            }

            // with studio calibration on, studio calibrates first and we capture the open hand after its countdown
            if (commands.calibrateOpen && settings.rokoko.commandApi.sendCalibrateToStudio)
            {
                commands.calibrateOpen = false;
                if (studioCommands.Calibrate(gameObject, settings.rokoko.commandApi))
                {
                    pendingOpenCalibrationAt = now + settings.rokoko.commandApi.countdownSeconds + 0.75;
                }
            }
            if (!double.IsNaN(pendingOpenCalibrationAt) && now >= pendingOpenCalibrationAt)
            {
                pendingOpenCalibrationAt = double.NaN;
                commands.calibrateOpen = true;
            }

            BeforeStep?.Invoke(commands);
            Engine.Step(now, Time.unscaledDeltaTime, commands);

            if (calibrationDirty && settings.persistCalibration)
            {
                calibrationDirty = false;
                CalibrationStore.Save(Engine);
            }
        }

        void Push(ReceivedFrame f)
        {
            int actorIndex = RokokoHandExtractor.SelectActor(f.frame, settings.rokoko.actorName);
            if (actorIndex < 0) return;
            var actor = f.frame.scene.actors[actorIndex];
            double ts = f.frame.scene.timestamp;
            if (RokokoHandExtractor.TryExtract(actor, HandSide.Left, ts, leftSample)) Engine.PushSample(HandSide.Left, leftSample, f.receivedAt);
            if (RokokoHandExtractor.TryExtract(actor, HandSide.Right, ts, rightSample)) Engine.PushSample(HandSide.Right, rightSample, f.receivedAt);
        }

        bool AnyArmDead()
        {
            foreach (SteveArmBinding a in arms)
            {
                if (!a.IsAlive) return true;
            }
            return false;
        }

        void OnDrawGizmos()
        {
            if (Engine == null) return;
            foreach (SteveArmBinding a in arms)
            {
                if (!a.IsAlive || a.Kind != ArmKind.Instrument) continue;
                RigidPose ee = Engine.EndEffector(a.Id);
                Gizmos.color = a.UnderControl ? Color.green : Color.gray;
                Gizmos.DrawWireSphere(ee.position.ToUnity(), 0.003f);
            }
        }
    }
}
