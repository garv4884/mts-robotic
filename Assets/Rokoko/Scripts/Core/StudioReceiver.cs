using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using UnityEngine;

namespace Rokoko.Core
{
    public class StudioReceiver : UDPReceiver
    {
        public event EventHandler<LiveFrame_v4> onStudioDataReceived;
        public bool useLZ4Compression = true;
        public bool verbose = false;

        public static int TotalPacketsReceived { get; private set; } = 0;
        public static int TotalFramesParsed { get; private set; } = 0;
        public static float LastPacketTimestamp { get; private set; } = 0f;
        public static string LastStreamedActorName { get; private set; } = "";
        public static string LastStatusMessage { get; private set; } = "";

        private static readonly System.Diagnostics.Stopwatch _stopwatch = System.Diagnostics.Stopwatch.StartNew();

        protected override void OnDataReceived(byte[] data, IPEndPoint endPoint)
        {
            LiveFrame_v4 liveFrame_V4 = null;
            byte[] uncompressed = null;
            try
            {
                base.OnDataReceived(data, endPoint);
                if (data == null || data.Length == 0) return;

                TotalPacketsReceived++;
                LastPacketTimestamp = (float)_stopwatch.Elapsed.TotalSeconds;

                // 1. Auto-detect format & decompress
                if (data[0] == '{')
                {
                    uncompressed = data;
                }
                else
                {
                    uncompressed = LZ4Wrapper.Decompress(data);
                    if (uncompressed == null || uncompressed.Length == 0)
                    {
                        uncompressed = data;
                    }
                }

                if (uncompressed == null || uncompressed.Length == 0)
                {
                    LastStatusMessage = $"Pkt #{TotalPacketsReceived}: empty payload";
                    return;
                }

                // 2. Convert from JSON
                string text = System.Text.Encoding.UTF8.GetString(uncompressed);
                liveFrame_V4 = JsonUtility.FromJson<LiveFrame_v4>(text);

                if (liveFrame_V4 == null)
                {
                    LastStatusMessage = $"Pkt #{TotalPacketsReceived}: JSON parse failed";
                    if (TotalPacketsReceived <= 3 || TotalPacketsReceived % 120 == 0)
                    {
                        Debug.LogWarning($"[Rokoko Receiver] Failed to parse JSON from packet #{TotalPacketsReceived} (raw={data.Length}B, decomp={uncompressed.Length}B). First 40 chars: {(text.Length > 40 ? text.Substring(0, 40) : text)}");
                    }
                    return;
                }

                TotalFramesParsed++;

                if (liveFrame_V4.scene.actors != null && liveFrame_V4.scene.actors.Length > 0)
                {
                    LastStreamedActorName = liveFrame_V4.scene.actors[0].name;
                }
                else if (liveFrame_V4.scene.characters != null && liveFrame_V4.scene.characters.Length > 0)
                {
                    LastStreamedActorName = liveFrame_V4.scene.characters[0].name;
                }

                LastStatusMessage = $"OK ({LastStreamedActorName})";

                if (TotalFramesParsed == 1 || TotalFramesParsed % 300 == 0)
                {
                    Debug.Log($"[Rokoko Receiver] ✓ Stream active: {TotalFramesParsed} frames parsed from actor '{LastStreamedActorName}'");
                }
            }
            catch (Exception ex)
            {
                LastStatusMessage = $"Error: {ex.Message}";
                if (TotalPacketsReceived <= 3 || TotalPacketsReceived % 120 == 0)
                {
                    Debug.LogWarning($"[Rokoko Receiver] Error processing UDP packet #{TotalPacketsReceived}: {ex.Message}");
                }
            }

            if (liveFrame_V4 != null)
            {
                onStudioDataReceived?.Invoke(this, liveFrame_V4);
            }
        }
    }
}