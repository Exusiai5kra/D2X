// Adapted from AkiR1n/ControllerHelper @ 405ac384 (v0.0.6-preview.2).
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ControllerHelper;

// On-demand USB check only. Never change the user's audio device or volume.
internal static class QuadHaptics
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 2)]
    internal sealed class QuadPcmWaveFormat : WaveFormat
    {
        static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");
        readonly short wValidBitsPerSample;
        readonly int dwChannelMask;
        readonly Guid subFormat;

        public QuadPcmWaveFormat(int sampleRate, int bits = 16, int channels = 4, uint channelMask = 0x33u)
            : base(sampleRate, bits, channels)
        {
            waveFormatTag = WaveFormatEncoding.Extensible;
            extraSize = 22;
            wValidBitsPerSample = (short)bits;
            dwChannelMask = unchecked((int)channelMask);
            subFormat = PcmSubFormat;
        }

        public override void Serialize(BinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write(wValidBitsPerSample);
            writer.Write(dwChannelMask);
            byte[] guid = subFormat.ToByteArray();
            writer.Write(guid, 0, guid.Length);
        }
    }

    public static bool IsQuadraphonic(int channels, uint channelMask) =>
        channels == 4 && (channelMask == 0u || (channelMask & 0x33u) == 0x33u || (channelMask & 0x603u) == 0x603u);

    internal static uint ReadChannelMask(WaveFormat fmt)
    {
        if (fmt.Encoding != WaveFormatEncoding.Extensible || fmt.ExtraSize < 22) return 0u;
        using var ms = new MemoryStream(48);
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            fmt.Serialize(bw);
        return ms.Length >= 28 ? BinaryPrimitives.ReadUInt32LittleEndian(ms.GetBuffer().AsSpan(24, 4)) : 0u;
    }

    static bool IsDualSense(MMDevice d)
    {
        try { return d.FriendlyName.Contains("DualSense", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
    public static byte[] BuildQuadHapticPcm(int sampleRate = 48000, int percent = 100)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        int frames = (int)Math.Round(sampleRate * 0.42);
        var pcm = new byte[frames * 8];
        const double freq = 120.0;
        double amp = 18000.0 * Math.Clamp(percent, 0, 100) / 100;
        const double pulseLen = 0.18;
        const double rightStart = 0.22;
        const double rightEnd = rightStart + pulseLen;

        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)sampleRate;
            short left = 0, right = 0;
            if (t <= pulseLen)
            {
                double u = t / pulseLen;
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * u));
                left = (short)Math.Round(amp * w * Math.Sin(2.0 * Math.PI * freq * t));
            }
            else if (t >= rightStart && t <= rightEnd)
            {
                double tr = t - rightStart;
                double u = tr / pulseLen;
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * u));
                right = (short)Math.Round(amp * w * Math.Sin(2.0 * Math.PI * freq * tr));
            }
            int offset = i * 8;
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + 4, 2), left);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + 6, 2), right);
        }
        return pcm;
    }

    static (MMDevice? Device, string? Error) FindUniqueRenderEndpoint()
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? speaker = null;
        try
        {
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                if (!IsDualSense(d)) { d.Dispose(); continue; }
                if (speaker != null)
                {
                    d.Dispose();
                    speaker.Dispose();
                    return (null, "发现多个 DualSense 播放设备，请只连接一只手柄。");
                }
                speaker = d;
            }
            if (speaker == null)
                return (null, "未找到 DualSense 播放设备，请用 USB 连接并检查 Windows 音频设置。");
            return (speaker, null);
        }
        catch
        {
            speaker?.Dispose();
            throw;
        }
    }

    public static string PlayQuadHapticsTest(int percent)
    {
        if (percent <= 0) return "震动已关闭 · 0%";
        MMDevice? speaker = null;
        try
        {
            string? findError;
            (speaker, findError) = FindUniqueRenderEndpoint();
            if (speaker == null) return findError!;

            int channels;
            uint mask;
            using (var client = speaker.AudioClient)
            {
                var fmt = client.MixFormat;
                channels = fmt.Channels;
                mask = ReadChannelMask(fmt);
            }
            if (!IsQuadraphonic(channels, mask))
                return "当前为 " + channels + " 声道，无法驱动 3/4 声道原生触觉，请先配置为四声道。";

            var vol = speaker.AudioEndpointVolume;
            if (vol.Mute || vol.MasterVolumeLevelScalar <= 0f)
                return "手柄音频已静音或音量为零，请调高触觉音量。";

            uint playMask = (mask == 0u || (mask & 0x33u) == 0x33u) ? 0x33u : 0x603u;
            var waveFormat = new QuadPcmWaveFormat(48000, 16, 4, playMask);
            using var memory = new MemoryStream(BuildQuadHapticPcm(48000, percent));
            using var stream = new RawSourceWaveStream(memory, waveFormat);
            using var output = new WasapiOut(speaker, AudioClientShareMode.Shared, false, 60);
            var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, e) => done.TrySetResult(e.Exception);
            output.Init(stream);
            output.Play();
            if (!done.Task.Wait(2500))
            {
                output.Stop();
                return "触觉播放超时，请检查手柄音频设备。";
            }
            var error = done.Task.Result;
            return error == null ? $"四声道左右触觉 · {percent}%" : "触觉播放出错 · " + error.Message;
        }
        finally
        {
            speaker?.Dispose();
        }
    }

}
