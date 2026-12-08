/*
 * 脚本：SideViewOriginalAttackPcm（仅测试）
 * 功能：从现有唯一 Gameplay Listener 读取实际 DSP 输出，旁录统一短音根的事实与真实 Play 请求。
 * 边界：不产生声音、不改音量、不可写入 Assets；受限混音 WAV 只留本任务本机证据目录。
 * 协作：临时附加到现有 Listener，显式导出或退出 Play 时清理组件及订阅。
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using A = Ossastra.Audio;

public sealed class SideViewOriginalAttackPcm : MonoBehaviour
{
    public static SideViewOriginalAttackPcm Instance { get; private set; }
    private readonly object gate = new object();
    private readonly List<object> issuedEvents = new List<object>();
    private A.GameAudioRoot root;
    private float[] pcm;
    private int count, channels, sampleRate, callbacks, maxFrames;
    private double started;
    private bool recording, channelChange;

    public void Begin(int seconds)
    {
        if (Instance != null || seconds <= 0 || seconds > 60) throw new InvalidOperationException("Single capture, duration 1–60 seconds required");
        root = A.GameAudioRoot.Instance;
        if (root == null || !root.IsOwner) throw new InvalidOperationException("Existing audio owner required");
        sampleRate = AudioSettings.outputSampleRate;
        if (sampleRate <= 0) throw new InvalidOperationException("DSP output sample rate unavailable");
        maxFrames = sampleRate * seconds;
        pcm = new float[checked(maxFrames * 8)];
        started = AudioSettings.dspTime;
        Instance = this;
        root.SfxObserved += OnSfx;
        lock (gate) recording = true;
    }

    private void OnSfx(A.GameAudioRoot.SfxObservation entry)
    {
        if (issuedEvents.Count >= 4096) return;
        issuedEvents.Add(new
        {
            seconds = AudioSettings.dspTime - started,
            entry.Request.EventId, entry.Request.FactKey, entry.Request.SourceId,
            entry.SourcePlayIssued, entry.PlaybackReason, entry.ClipName, entry.Provenance
        });
    }

    private void OnAudioFilterRead(float[] data, int channelCount)
    {
        // 音频线程只拷贝 DSP 块，不访问 Unity 对象、不分配或写文件。
        lock (gate)
        {
            if (!recording || channelCount <= 0 || channelCount > 8) return;
            if (channels == 0) channels = channelCount;
            if (channels != channelCount) { channelChange = true; recording = false; return; }
            int length = Math.Min(data.Length, maxFrames * channels - count);
            if (length <= 0) return;
            Array.Copy(data, 0, pcm, count, length);
            count += length;
            callbacks++;
        }
    }

    public object SaveAndStop(string wavePath)
    {
        string path = Path.GetFullPath(wavePath);
        string repoArtifacts = Path.GetFullPath(Path.Combine(Application.dataPath, "../artifacts/SV-ACTION-ORIGINAL-FX"));
        const string outerArtifacts = "E:/WORLDCREATOR/XingHaiHuiLang/artifacts/SV-ACTION-ORIGINAL-FX";
        const string outerWork = "E:/WORLDCREATOR/XingHaiHuiLang/work/OSSASTRA/SV-ACTION-ORIGINAL-FX";
        bool Under(string parent) => path.StartsWith(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !(Under(repoArtifacts) || Under(outerArtifacts) || Under(outerWork)))
            throw new ArgumentException("Capture path must be a WAV under the task's private evidence directory", nameof(wavePath));
        if (File.Exists(path)) throw new IOException("Refuse to overwrite evidence: " + path);
        lock (gate) recording = false;
        try
        {
            if (callbacks == 0 || count <= 0 || channelChange) throw new InvalidOperationException("No stable Listener DSP PCM captured");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            double squareSum = 0;
            float peak = 0;
            using (var writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write)))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + count * 2);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)channels);
                writer.Write(sampleRate); writer.Write(sampleRate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(count * 2);
                for (int i = 0; i < count; i++)
                {
                    float value = pcm[i];
                    peak = Math.Max(peak, Math.Abs(value));
                    squareSum += (double)value * value;
                    writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(value, -1, 1) * 32767));
                }
            }
            return new
            {
                source = "REAL_GAMEPLAY_LISTENER_DSP", path, callbacks, samples = count, sampleRate, channels,
                seconds = (double)count / sampleRate / channels, peak, rms = Math.Sqrt(squareSum / count), events = issuedEvents.ToArray(),
                distribution = "LOCAL_ONLY_INCLUDES_RESTRICTED_MIX", profile = root != null ? root.ContentProfile?.profileId : null
            };
        }
        finally { DestroyImmediate(this); }
    }

    private void OnDestroy()
    {
        lock (gate) recording = false;
        if (root != null) root.SfxObserved -= OnSfx;
        if (Instance == this) Instance = null;
    }
}

