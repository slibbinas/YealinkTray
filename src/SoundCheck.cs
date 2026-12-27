// Sound check after a switch: a quiet beep through the new output, then the microphone is listened to until it
// picks up a voice. Only the loudness is measured; nothing is recorded.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace YealinkTray
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public int SampleRate, BytesPerSecond;
        public ushort BlockAlign, Bits, ExtraSize;

        public static WaveFormat Pcm16(int sampleRate, int channels)
        {
            return new WaveFormat
            {
                Tag = 1,
                Channels = (ushort)channels,
                SampleRate = sampleRate,
                BytesPerSecond = sampleRate * channels * 2,
                BlockAlign = (ushort)(channels * 2),
                Bits = 16
            };
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long period, ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long devicePosition, out long time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    enum CheckStep { Listening, Heard, Silent, MicrophoneError }

    // Decides from the loudness of 20 ms blocks (dBFS) whether someone spoke.
    sealed class VoiceDetector
    {
        const double MinimumDb = -50;    // quieter than this is never a voice
        const double AboveNoiseDb = 12;  // a voice stands out from the room noise by this much
        const int BlocksNeeded = 5;      // about 100 ms of sound, so a click does not count

        double noise = double.MaxValue;
        int loud;

        public bool Add(double db)
        {
            if (db > SoundCheck.SilenceDb) noise = Math.Min(noise, db);
            bool voice = db >= MinimumDb && db >= noise + AboveNoiseDb;
            loud = voice ? loud + 1 : Math.Max(0, loud - 1);
            return loud >= BlocksNeeded;
        }
    }

    sealed class SoundCheck
    {
        public const double SilenceDb = -100;
        const double BeepVolume = 0.06;
        const double LowTone = 740, HighTone = 988;
        const int ListenMs = 6000;
        const int SettleMs = 250; // the end of the beep must not reach the microphone
        const int RenderRate = 48000, CaptureRate = 16000, BlockFrames = CaptureRate / 50;
        const uint ConvertFormat = 0x80000000 | 0x08000000; // AUTOCONVERTPCM, SRC_DEFAULT_QUALITY
        const int BufferSilent = 2;

        readonly Action<SoundCheck, CheckStep, bool, double> report;
        volatile bool cancelled;

        // report: this check, the step, whether the beep was played, the microphone level in dBFS.
        // It is called on a background thread.
        public SoundCheck(string renderId, string captureId, Action<SoundCheck, CheckStep, bool, double> report)
        {
            this.report = report;
            new Thread(delegate() { Run(renderId, captureId); }) { IsBackground = true }.Start();
        }

        public void Cancel() { cancelled = true; }

        void Report(CheckStep step, bool played, double db)
        {
            if (!cancelled) report(this, step, played, db);
        }

        void Run(string renderId, string captureId)
        {
            bool played = Try(delegate { Play(renderId, LowTone); });
            if (cancelled) return;
            Thread.Sleep(SettleMs);
            bool heard = false;
            bool opened = Try(delegate { heard = Listen(captureId, played); });
            if (cancelled) return;
            Report(!opened ? CheckStep.MicrophoneError : heard ? CheckStep.Heard : CheckStep.Silent, played, SilenceDb);
            if (heard) Try(delegate { Play(renderId, LowTone, HighTone); });
        }

        // A device can be unplugged or blocked by the privacy settings at any moment; the popup then shows it.
        static bool Try(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (COMException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static void Check(int hr) { Marshal.ThrowExceptionForHR(hr); }

        static IAudioClient Open(string deviceId, WaveFormat format, int bufferMs)
        {
            var enumerator = CoreAudio.CreateEnumerator();
            IMMDevice device;
            Check(enumerator.GetDevice(deviceId, out device));
            var iid = typeof(IAudioClient).GUID;
            object client;
            Check(device.Activate(ref iid, 23, IntPtr.Zero, out client)); // CLSCTX_ALL
            Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
            var audio = (IAudioClient)client;
            Check(audio.Initialize(0, ConvertFormat, bufferMs * 10000L, 0, ref format, IntPtr.Zero));
            return audio;
        }

        static object Service(IAudioClient audio, Type type)
        {
            var iid = type.GUID;
            object service;
            Check(audio.GetService(ref iid, out service));
            return service;
        }

        void Play(string deviceId, params double[] tones)
        {
            var samples = Beep(tones);
            int frames = samples.Length / 2;
            var audio = Open(deviceId, WaveFormat.Pcm16(RenderRate, 2), frames * 1000 / RenderRate + 100);
            var render = (IAudioRenderClient)Service(audio, typeof(IAudioRenderClient));
            IntPtr data;
            Check(render.GetBuffer(frames, out data));
            Marshal.Copy(samples, 0, data, samples.Length);
            Check(render.ReleaseBuffer(frames, 0));
            Check(audio.Start());
            int left = frames;
            while (left > 0 && !cancelled)
            {
                Thread.Sleep(10);
                Check(audio.GetCurrentPadding(out left));
            }
            Thread.Sleep(50); // the last period is still playing
            audio.Stop();
            Marshal.ReleaseComObject(render);
            Marshal.ReleaseComObject(audio);
        }

        // Stereo 16-bit samples; starts with silence, because a wireless headset needs a moment to wake up.
        static short[] Beep(double[] tones)
        {
            int lead = RenderRate / 5, tone = RenderRate * 13 / 100, step = RenderRate * 15 / 100, fade = RenderRate * 15 / 1000;
            var samples = new short[(lead + step * tones.Length) * 2];
            for (int t = 0; t < tones.Length; t++)
                for (int i = 0; i < tone; i++)
                {
                    double envelope = Math.Min(1, Math.Min(i, tone - i) / (double)fade);
                    var s = (short)(short.MaxValue * BeepVolume * envelope * Math.Sin(2 * Math.PI * tones[t] * i / RenderRate));
                    int at = (lead + step * t + i) * 2;
                    samples[at] = s;
                    samples[at + 1] = s;
                }
            return samples;
        }

        bool Listen(string deviceId, bool played)
        {
            var detector = new VoiceDetector();
            var audio = Open(deviceId, WaveFormat.Pcm16(CaptureRate, 1), 200);
            var capture = (IAudioCaptureClient)Service(audio, typeof(IAudioCaptureClient));
            Check(audio.Start());
            Report(CheckStep.Listening, played, SilenceDb);
            var end = DateTime.UtcNow.AddMilliseconds(ListenMs);
            bool heard = false;
            double sum = 0;
            int count = 0;
            var block = new short[0];
            while (!heard && !cancelled && DateTime.UtcNow < end)
            {
                Thread.Sleep(20);
                int packet;
                Check(capture.GetNextPacketSize(out packet));
                while (packet > 0 && !heard)
                {
                    IntPtr data;
                    int frames, flags;
                    long position, time;
                    Check(capture.GetBuffer(out data, out frames, out flags, out position, out time));
                    if (block.Length < frames) block = new short[frames];
                    if ((flags & BufferSilent) != 0) Array.Clear(block, 0, frames);
                    else Marshal.Copy(data, block, 0, frames);
                    Check(capture.ReleaseBuffer(frames));
                    for (int i = 0; i < frames && !heard; i++)
                    {
                        double v = block[i] / 32768.0;
                        sum += v * v;
                        if (++count < BlockFrames) continue;
                        double db = Math.Max(SilenceDb, 10 * Math.Log10(sum / count + 1e-12));
                        sum = 0;
                        count = 0;
                        heard = detector.Add(db);
                        Report(CheckStep.Listening, played, db);
                    }
                    Check(capture.GetNextPacketSize(out packet));
                }
            }
            audio.Stop();
            Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(audio);
            return heard;
        }
    }
}
