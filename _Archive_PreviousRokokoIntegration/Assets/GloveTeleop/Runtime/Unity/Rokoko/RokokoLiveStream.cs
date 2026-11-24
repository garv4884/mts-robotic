using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Threading;
using Rokoko;
using Rokoko.Core;

namespace GloveTeleop.Unity
{
    public enum ReceiverMode
    {
        // share the socket of a rokoko StudioManager when the scene has one, otherwise open our own
        Auto = 0,
        Own = 1,
        ShareWithStudioManager = 2,
    }

    [Serializable]
    public class RokokoCommandSettings
    {
        // asks studio to run its own glove calibration on F5, needs Settings > Command API enabled in studio
        public bool sendCalibrateToStudio = false;
        public string ipAddress = "127.0.0.1";
        public int port = 14053;
        public string apiKey = "1234";
        public string deviceId = "";
        public int countdownSeconds = 3;
        public bool verbose = false;
    }

    [Serializable]
    public class RokokoStreamSettings
    {
        public int port = 14043;
        public bool useLZ4 = true;
        public ReceiverMode mode = ReceiverMode.Auto;
        public string actorName = "";
        public bool verbose = false;
        public int maxQueuedFrames = 256;
        public RokokoCommandSettings commandApi = new RokokoCommandSettings();
    }

    public struct ReceivedFrame
    {
        public LiveFrame_v4 frame;
        public double receivedAt;
    }

    // counts raw packets so the hud can tell "nothing arriving" from "arriving but not json v3"
    sealed class CountingStudioReceiver : StudioReceiver
    {
        long packets;

        public long Packets => Interlocked.Read(ref packets);

        protected override void OnDataReceived(byte[] data, IPEndPoint endPoint)
        {
            Interlocked.Increment(ref packets);
            base.OnDataReceived(data, endPoint);
        }
    }

    // keeps every frame studio sends, in order, so the filters see the real sample rate
    public sealed class RokokoLiveStream : IDisposable
    {
        static readonly FieldInfo ManagerReceiverField =
            typeof(StudioManager).GetField("studioReceiver", BindingFlags.Instance | BindingFlags.NonPublic);

        readonly RokokoStreamSettings settings;
        readonly Func<double> clock;
        readonly object gate = new object();
        readonly Queue<ReceivedFrame> queue = new Queue<ReceivedFrame>();

        CountingStudioReceiver own;
        StudioReceiver shared;
        StudioManager manager;
        bool managerSearched;
        double retryOwnAt;
        long frames;
        long lastFrameTicks;

        public RokokoLiveStream(RokokoStreamSettings settings, Func<double> clock)
        {
            this.settings = settings ?? new RokokoStreamSettings();
            this.clock = clock ?? (() => MonotonicClock.Now);
        }

        public bool OwnsSocket => own != null;
        public bool Sharing => shared != null;
        public bool Listening => (own != null && own.IsListening()) || shared != null;
        public long Packets => own != null ? own.Packets : -1;
        public long Frames => Interlocked.Read(ref frames);
        public int Port => settings.port;
        public string LastError { get; private set; } = "";

        public double LastFrameAt
        {
            get
            {
                long t = Interlocked.Read(ref lastFrameTicks);
                return t == 0 ? double.NegativeInfinity : t / 1e6;
            }
        }

        // call from SceneManager.sceneLoaded, which runs before the new scene's Start, so a
        // StudioManager in that scene can bind the port before we would grab it
        public void OnSceneChanged()
        {
            manager = UnityEngine.Object.FindObjectOfType<StudioManager>();
            managerSearched = true;
            if (settings.mode != ReceiverMode.Own && manager != null) CloseOwn();
            if (shared != null) DetachShared();
        }

        public void Update()
        {
            if (!managerSearched)
            {
                manager = UnityEngine.Object.FindObjectOfType<StudioManager>();
                managerSearched = true;
            }

            bool share = settings.mode == ReceiverMode.ShareWithStudioManager ||
                         (settings.mode == ReceiverMode.Auto && manager != null);
            if (share)
            {
                CloseOwn();
                AttachShared();
            }
            else
            {
                DetachShared();
                if (own == null && clock() >= retryOwnAt) OpenOwn();
            }
        }

        public void Drain(List<ReceivedFrame> into)
        {
            lock (gate)
            {
                while (queue.Count > 0) into.Add(queue.Dequeue());
            }
        }

        public void Dispose()
        {
            DetachShared();
            CloseOwn();
            lock (gate) queue.Clear();
        }

        void OpenOwn()
        {
            var r = new CountingStudioReceiver
            {
                receivePortNumber = settings.port,
                useLZ4Compression = settings.useLZ4,
                verbose = settings.verbose,
            };
            r.onStudioDataReceived += OnFrame;
            try
            {
                r.Initialize();
                r.StartListening();
            }
            catch (Exception e)
            {
                LastError = e.Message;
            }
            if (!r.IsListening())
            {
                r.onStudioDataReceived -= OnFrame;
                r.Dispose();
                LastError = "port " + settings.port + " busy";
                retryOwnAt = clock() + 5.0;
                return;
            }
            LastError = "";
            own = r;
        }

        void CloseOwn()
        {
            if (own == null) return;
            own.onStudioDataReceived -= OnFrame;
            own.Dispose();
            own = null;
        }

        void AttachShared()
        {
            if (manager == null || ManagerReceiverField == null) return;
            var r = ManagerReceiverField.GetValue(manager) as StudioReceiver;
            if (r == null || ReferenceEquals(r, shared)) return;
            DetachShared();
            shared = r;
            shared.onStudioDataReceived += OnFrame;
        }

        void DetachShared()
        {
            if (shared == null) return;
            shared.onStudioDataReceived -= OnFrame;
            shared = null;
        }

        void OnFrame(object sender, LiveFrame_v4 frame)
        {
            if (frame == null) return;
            double now = clock();
            lock (gate)
            {
                queue.Enqueue(new ReceivedFrame { frame = frame, receivedAt = now });
                int max = Math.Max(8, settings.maxQueuedFrames);
                while (queue.Count > max) queue.Dequeue();
            }
            Interlocked.Increment(ref frames);
            Interlocked.Exchange(ref lastFrameTicks, (long)(now * 1e6) + 1);
        }
    }
}
