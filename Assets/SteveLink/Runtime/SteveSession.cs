// STEVE side of the hand-off with the OramaVR Medical (MAGES) app (Level 3 robotic surgery).
//  * Launched by the deep link  stevesim://start?session=..&task=Training1&input=gloves&limit=600&return=oramavrmedical
//    (Android VIEW intent; Application.absoluteURL on a cold start, Application.deepLinkActivated when running).
//    In the Editor / on desktop the MAGES Editor drops the same URI in %TEMP%/OramaVR-SteveLink/launch.uri.
//  * Opens the task scene, records SteveSessionMetrics, and when the task is complete (all targets reached),
//    the time limit runs out, or the trainee presses Finish, sends  oramavrmedical://steve-result?...  back and
//    closes (Android), so the trainee lands in the MAGES report.
// Without a launch link (STEVE opened by itself) nothing changes: STEVE works as before.

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OramaVR.SteveLink
{
    public sealed class SteveSession : MonoBehaviour
    {
        public static SteveSession Instance { get; private set; }

        /// <summary>The running hand-off, or null when STEVE was opened on its own.</summary>
        public SteveLaunchRequest Request { get; private set; }
        public SteveSessionMetrics Metrics { get; private set; }
        public bool Returned { get; private set; }
        public float TimeLeft => Request == null || Metrics == null ? float.PositiveInfinity : Request.limitSeconds - Metrics.Elapsed;

        /// <summary>Seconds between the end of the task and the hand-back, while the debrief shows.</summary>
        public const float ReturnDelaySeconds = 7f;
        /// <summary>The result being returned (set by Finish), for the debrief.</summary>
        public SteveResult LastResult { get; private set; }
        public float ReturnAt { get; private set; }

        float nextPoll;
        bool resultSent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            var go = new GameObject("[SteveSession]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SteveSession>();
            Application.deepLinkActivated += uri => Instance.Begin(uri);
            SceneManager.sceneLoaded += (s, m) => Instance.OnSceneLoaded();
            if (!string.IsNullOrEmpty(Application.absoluteURL)) Instance.Begin(Application.absoluteURL);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Desktop testing beside the OramaVR Editor: keep running (and polling for a launch) without focus.
            Application.runInBackground = true;
#endif
        }

        void Begin(string uri)
        {
            var r = SteveLaunchRequest.FromUri(uri);
            if (r == null) return;
            Debug.Log("[SteveLink] session start: " + uri);
            Request = r;
            Returned = false;
            resultSent = false;
            SteveVR.SteveInputMode.ResetSessionOverride(); // this session's input choice (gloves / controllers) applies
            Metrics = null;
            string path = "Assets/" + r.task + ".unity";
            if (SceneUtility.GetBuildIndexByScenePath(path) < 0)
            {
                Debug.LogWarning("[SteveLink] task scene not in the build: " + path + " (using Training1_LR)");
                r.task = "Training1_LR";
                path = "Assets/Training1_LR.unity";
            }

            // Always a fresh copy of the task scene: an already-open one may hold a finished earlier run
            // (objects left on their targets), which would never start or complete the new session.
            SceneManager.LoadScene(path);
        }

        void OnSceneLoaded()
        {
            if (Request == null || Returned) return;
            if (SceneManager.GetActiveScene().name != Request.task) return;
            if (SteveSessionMetrics.Current != null) Destroy(SteveSessionMetrics.Current.gameObject);
            Metrics = SteveSessionMetrics.CreateFor(Request.task);
        }

        void Update()
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            // Desktop transport: the MAGES Editor (or player) on this PC drops its launch URI in a file.
            if (Time.unscaledTime >= nextPoll)
            {
                nextPoll = Time.unscaledTime + 0.5f;
                string uri = SteveLinkProtocol.TakeFile(SteveLinkProtocol.LaunchFile);
                if (uri != null) Begin(uri);
            }
#endif
            if (Request == null || Returned || Metrics == null) return;
            if (Metrics.Complete) Finish("completed");
            else if (Metrics.Started && TimeLeft <= 0f) Finish("timeout");
        }

        /// <summary>Ends the session and returns to MAGES. Finish from the VR panel counts as aborted unless complete.</summary>
        public void Finish(string status = null)
        {
            if (Request == null || Returned) return;
            if (status == null) status = Metrics != null && Metrics.Complete ? "completed" : "aborted";
            Returned = true;
            var result = Metrics != null
                ? Metrics.ToResult(Request.session, Request.task, status)
                : new SteveResult { session = Request.session, task = Request.task, status = status };
            LastResult = result;
            ReturnAt = Time.unscaledTime + ReturnDelaySeconds;
            StartCoroutine(Return(result));
        }

        IEnumerator Return(SteveResult result)
        {
            Debug.Log("[SteveLink] returning: " + result.ToUri());
            // Let the trainee read the debrief (score, what cost points) before the headset switches app.
            yield return new WaitForSecondsRealtime(ReturnDelaySeconds);
            SteveLinkProtocol.Send(result.ToUri(), SteveLinkProtocol.ResultFile);
            resultSent = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            // Normally OramaVR comes to the front within a second and STEVE is paused: OnApplicationPause exits then.
            // (Unity stops this coroutine while paused, so the timer below never ran and STEVE stayed alive in the
            // background; the next launch then waited ~10 s in passthrough for Android to kill it.) The timer only
            // matters if STEVE is not paused, e.g. OramaVR is not installed.
            yield return new WaitForSecondsRealtime(1f);
            ExitProcess();
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void OnApplicationPause(bool paused)
        {
            // The result is sent and OramaVR has taken the headset: end STEVE now, so the next task starts clean
            // and fast instead of Android tearing down a frozen STEVE first.
            if (paused && Returned && resultSent)
            {
                Debug.Log("[SteveLink] paused after returning the result: exiting");
                ExitProcess();
            }
        }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>
        /// Ends STEVE completely, so the next launch from OramaVR is a clean cold start. Application.Quit() only
        /// finished the activity: Android kept the process, and the next VIEW intent started a new activity in that
        /// process, where the Unity player cannot start again (the Quest showed STEVE as open, but nothing rendered,
        /// only passthrough). Removing the task and killing the process avoids that; the next launch reads its
        /// deep link from Application.absoluteURL, as on any cold start.
        /// </summary>
        static void ExitProcess()
        {
            PlayerPrefs.Save();
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                    activity.Call("finishAndRemoveTask");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SteveLink] finishAndRemoveTask failed: " + e.Message);
            }

            try
            {
                using (var process = new AndroidJavaClass("android.os.Process"))
                    process.CallStatic("killProcess", process.CallStatic<int>("myPid"));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SteveLink] killProcess failed: " + e.Message);
                Application.Quit();
            }
        }
#endif
    }
}
