using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Loupedeck.MXGameFeelPlugin.Settings;

namespace Loupedeck.MXGameFeelPlugin.Engine
{
    public sealed class WasapiProcessAudio : IDisposable
    {
        public const int BandCount = 48;
        private const int FftSize = 1024;
        private const int HopSize = 256; // 5.33 ms per analysis frame (187.5 Hz)
        private const float SampleRate = 48000f;
        private const float MinEqHz = 20f;
        private const float MaxEqHz = 10000f;

        private static readonly float[] HannWindow = new float[FftSize];
        private static readonly int[] BitRev = new int[FftSize];
        private static readonly float[] BandCenterHz = new float[BandCount];
        private static readonly float[] BandLowBin = new float[BandCount];
        private static readonly float[] BandHighBin = new float[BandCount];

        static WasapiProcessAudio()
        {
            int bits = 10; // log2(1024)
            for (int i = 0; i < FftSize; i++)
            {
                HannWindow[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
                int x = i, rev = 0;
                for (int b = 0; b < bits; b++) { rev = (rev << 1) | (x & 1); x >>= 1; }
                BitRev[i] = rev;
            }

            float ratio = MaxEqHz / MinEqHz;
            float hzPerBin = SampleRate / FftSize; // 46.875 Hz
            for (int b = 0; b < BandCount; b++)
            {
                float fLo = MinEqHz * MathF.Pow(ratio, b / (float)BandCount);
                float fHi = MinEqHz * MathF.Pow(ratio, (b + 1) / (float)BandCount);
                BandCenterHz[b] = MathF.Sqrt(fLo * fHi);
                BandLowBin[b] = fLo / hzPerBin;
                BandHighBin[b] = fHi / hzPerBin;
            }
        }

        private sealed class ZoneTracker
        {
            public bool Armed = true;
            public float PeakSinceFire;
            public float ValleyFloor = 0.04f;
            public float SlowFloor = 0.04f;

            public void Reset()
            {
                Armed = true;
                PeakSinceFire = 0f;
                ValleyFloor = 0.04f;
                SlowFloor = 0.04f;
            }

            // Returns: 1 = Trigger, -1 = Music Filtered (loud but flat), 0 = Silent/Cooling
            public int Evaluate(float level, float threshold, float spikeRatio, float reArmDrop)
            {
                // Update slow ambient/music floor slowly upward, faster downward
                if (level > SlowFloor)
                    SlowFloor = (SlowFloor * 0.985f) + (level * 0.015f);
                else
                    SlowFloor = (SlowFloor * 0.92f) + (level * 0.08f);

                // If audio dropped well below threshold, always re-arm cleanly
                if (level < threshold * 0.85f)
                {
                    Armed = true;
                    PeakSinceFire = 0f;
                    ValleyFloor = MathF.Min(ValleyFloor * 0.85f + level * 0.15f, level);
                    return 0;
                }

                if (!Armed)
                {
                    // Track the highest point of the current shot/impact
                    if (level > PeakSinceFire)
                    {
                        PeakSinceFire = level;
                    }
                    else if (level <= PeakSinceFire * (1f - reArmDrop))
                    {
                        // Amplitude dipped enough between rapid shots -> RE-ARM immediately!
                        Armed = true;
                        ValleyFloor = level;
                    }
                    return 0;
                }

                // Track local valley while armed so the very next upward transient triggers crisply
                if (level < ValleyFloor)
                {
                    ValleyFloor = level;
                }
                else
                {
                    ValleyFloor = (ValleyFloor * 0.94f) + (level * 0.06f);
                }

                if (level >= threshold)
                {
                    float baseline = MathF.Max(MathF.Min(ValleyFloor, SlowFloor), 0.04f);
                    float localRise = level / MathF.Max(ValleyFloor, 0.04f);
                    float floorRatio = level / baseline;

                    // Trigger if either sharp rapid-fire jump from valley OR strong rise over floor
                    if (localRise >= spikeRatio || floorRatio >= spikeRatio * 1.10f)
                    {
                        Armed = false;
                        PeakSinceFire = level;
                        ValleyFloor = level;
                        return 1;
                    }
                    return -1; // Above threshold but too steady (music/hum)
                }

                return 0;
            }
        }

        private CancellationTokenSource? _cts;
        private Task? _captureTask;
        private uint _currentPid;

        private float[] _sampleBuffer = Array.Empty<float>();
        private readonly float[] _ring = new float[FftSize];
        private int _ringWrite;
        private int _hopCounter;

        private readonly float[] _fftRe = new float[FftSize];
        private readonly float[] _fftIm = new float[FftSize];
        private readonly float[] _mag = new float[FftSize / 2];
        private readonly float[] _rawBands = new float[BandCount];
        private readonly float[] _visBands = new float[BandCount];
        private readonly object _eqLock = new();

        private readonly ZoneTracker _lightTracker = new();
        private readonly ZoneTracker _heavyTracker = new();

        private long _lastLightTicks;
        private long _lastHeavyTicks;
        private long _lastFilteredTicks;

        private readonly Func<EffectiveDspSettings> _getDsp;
        private readonly Action<string, bool> _onHapticTriggered;

        public string Status { get; private set; } = "Idle";
        public float LastLightLevel { get; private set; }
        public float LastHeavyLevel { get; private set; }
        public int TriggerCount { get; private set; }

        public bool IsLightFlashing => (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastLightTicks)) < TimeSpan.FromMilliseconds(200).Ticks;
        public bool IsHeavyFlashing => (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastHeavyTicks)) < TimeSpan.FromMilliseconds(280).Ticks;
        public bool IsMusicFiltered =>
            !IsLightFlashing && !IsHeavyFlashing &&
            (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastFilteredTicks)) < TimeSpan.FromMilliseconds(280).Ticks;

        public WasapiProcessAudio(Func<EffectiveDspSettings> getDsp, Action<string, bool> onHapticTriggered)
        {
            _getDsp = getDsp;
            _onHapticTriggered = onHapticTriggered;
        }

        public int[] CopyVisualBands()
        {
            var res = new int[BandCount];
            lock (_eqLock)
            {
                for (int i = 0; i < BandCount; i++)
                    res[i] = Math.Clamp((int)MathF.Round(_visBands[i] * 100f), 0, 100);
            }
            return res;
        }

        public void AttachToProcess(uint pid)
        {
            if (_currentPid == pid && _captureTask is { IsCompleted: false }) return;
            Stop();
            _currentPid = pid;
            Array.Clear(_ring);
            _ringWrite = 0;
            _hopCounter = 0;
            _lightTracker.Reset();
            _heavyTracker.Reset();
            Status = $"Connecting to PID {pid}...";
            _cts = new CancellationTokenSource();
            _captureTask = Task.Factory.StartNew(
                () => CaptureLoopAsync(pid, _cts.Token).GetAwaiter().GetResult(),
                _cts.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        public void Stop()
        {
            _cts?.Cancel();
            _currentPid = 0;
            LastLightLevel = 0f;
            LastHeavyLevel = 0f;
            lock (_eqLock) Array.Clear(_visBands);
            Status = "Idle";
        }

        private async Task CaptureLoopAsync(uint pid, CancellationToken ct)
        {
            IAudioClient? audioClient = null;
            IAudioCaptureClient? captureClient = null;
            EventWaitHandle? audioEvent = null;

            try
            {
                var (client, actHr) = await ActivateProcessLoopbackAsync(pid, ct);
                if (client == null)
                {
                    Status = $"Activate failed (HR: 0x{actHr:X8})";
                    return;
                }
                audioClient = client;

                var format = new WAVEFORMATEX
                {
                    wFormatTag = 3,
                    nChannels = 2,
                    nSamplesPerSec = 48000,
                    wBitsPerSample = 32,
                    nBlockAlign = 8,
                    nAvgBytesPerSec = 48000 * 8,
                    cbSize = 0
                };

                bool useEventCallback = false;
                var fmtPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WAVEFORMATEX>());
                try
                {
                    Marshal.StructureToPtr(format, fmtPtr, false);
                    int hr = audioClient.Initialize(0, 0x88060000u, 100_000, 0, fmtPtr, Guid.Empty);
                    if (hr >= 0) useEventCallback = true;
                    else
                    {
                        hr = audioClient.Initialize(0, 0x88020000u, 100_000, 0, fmtPtr, Guid.Empty);
                        if (hr < 0) hr = audioClient.Initialize(0, 0x00020000u, 100_000, 0, fmtPtr, Guid.Empty);
                    }
                    if (hr < 0)
                    {
                        Status = $"Initialize failed (HR: 0x{hr:X8})";
                        return;
                    }
                }
                finally { Marshal.FreeCoTaskMem(fmtPtr); }

                if (useEventCallback)
                {
                    audioEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
                    int evHr = audioClient.SetEventHandle(audioEvent.SafeWaitHandle.DangerousGetHandle());
                    if (evHr < 0) useEventCallback = false;
                }

                var iidCapture = typeof(IAudioCaptureClient).GUID;
                Marshal.ThrowExceptionForHR(audioClient.GetService(ref iidCapture, out object capObj));
                captureClient = (IAudioCaptureClient)capObj;

                Marshal.ThrowExceptionForHR(audioClient.Start());
                Status = useEventCallback
                    ? $"Capturing PID {pid} (48-Band FFT · 187 Hz)"
                    : $"Capturing PID {pid} (48-Band FFT · Poll)";

                var waitHandles = useEventCallback && audioEvent != null
                    ? new WaitHandle[] { audioEvent, ct.WaitHandle }
                    : null;

                while (!ct.IsCancellationRequested)
                {
                    if (waitHandles != null)
                    {
                        WaitHandle.WaitAny(waitHandles, 15);
                        if (ct.IsCancellationRequested) break;
                    }

                    captureClient.GetNextPacketSize(out uint packetFrames);
                    while (packetFrames > 0 && !ct.IsCancellationRequested)
                    {
                        captureClient.GetBuffer(out IntPtr dataPtr, out uint framesAvailable, out uint flags, out _, out _);
                        try
                        {
                            bool isSilent = (flags & 0x2) != 0;
                            if (!isSilent && framesAvailable > 0 && dataPtr != IntPtr.Zero)
                            {
                                ProcessFloatStereo(dataPtr, (int)framesAvailable);
                            }
                            else if (isSilent)
                            {
                                DecayVisualSilence();
                            }
                        }
                        finally
                        {
                            captureClient.ReleaseBuffer(framesAvailable);
                        }
                        captureClient.GetNextPacketSize(out packetFrames);
                    }

                    if (waitHandles == null) Thread.Sleep(2);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Status = $"Error: {ex.Message}";
            }
            finally
            {
                try { audioClient?.Stop(); } catch { }
                audioEvent?.Dispose();
                if (captureClient != null && OperatingSystem.IsWindows()) { Marshal.ReleaseComObject(captureClient); }
                if (audioClient != null && OperatingSystem.IsWindows()) { Marshal.ReleaseComObject(audioClient); }
            }
        }

        private void DecayVisualSilence()
        {
            LastLightLevel *= 0.8f;
            LastHeavyLevel *= 0.8f;
            lock (_eqLock)
            {
                for (int i = 0; i < BandCount; i++) _visBands[i] *= 0.78f;
            }
        }

        private void ProcessFloatStereo(IntPtr dataPtr, int frames)
        {
            int totalSamples = frames * 2;
            if (_sampleBuffer.Length < totalSamples) _sampleBuffer = new float[totalSamples];
            Marshal.Copy(dataPtr, _sampleBuffer, 0, totalSamples);

            for (int f = 0; f < frames; f++)
            {
                float mono = (_sampleBuffer[f * 2] + _sampleBuffer[f * 2 + 1]) * 0.5f;
                _ring[_ringWrite] = mono;
                _ringWrite = (_ringWrite + 1) & (FftSize - 1);
                _hopCounter++;

                if (_hopCounter >= HopSize)
                {
                    _hopCounter = 0;
                    AnalyzeFftFrame();
                }
            }
        }

        private void AnalyzeFftFrame()
        {
            // 1. Copy windowed ring buffer in bit-reversed order
            int readIdx = _ringWrite;
            for (int i = 0; i < FftSize; i++)
            {
                int rev = BitRev[i];
                _fftRe[rev] = _ring[(readIdx + i) & (FftSize - 1)] * HannWindow[i];
                _fftIm[rev] = 0f;
            }

            // 2. Iterative Radix-2 Cooley-Tukey FFT
            for (int len = 2; len <= FftSize; len <<= 1)
            {
                int half = len >> 1;
                float ang = -2f * MathF.PI / len;
                float wStepRe = MathF.Cos(ang);
                float wStepIm = MathF.Sin(ang);

                for (int i = 0; i < FftSize; i += len)
                {
                    float wRe = 1f, wIm = 0f;
                    for (int j = 0; j < half; j++)
                    {
                        int u = i + j;
                        int v = u + half;
                        float tRe = _fftRe[v] * wRe - _fftIm[v] * wIm;
                        float tIm = _fftRe[v] * wIm + _fftIm[v] * wRe;

                        _fftRe[v] = _fftRe[u] - tRe;
                        _fftIm[v] = _fftIm[u] - tIm;
                        _fftRe[u] += tRe;
                        _fftIm[u] += tIm;

                        float nextRe = wRe * wStepRe - wIm * wStepIm;
                        wIm = wRe * wStepIm + wIm * wStepRe;
                        wRe = nextRe;
                    }
                }
            }

            // 3. Magnitudes (normalized for Hann coherent gain)
            const float normScale = 4f / FftSize;
            int halfN = FftSize / 2;
            for (int k = 0; k < halfN; k++)
            {
                _mag[k] = MathF.Sqrt(_fftRe[k] * _fftRe[k] + _fftIm[k] * _fftIm[k]) * normScale;
            }

            // 4. Aggregate into 48 log-spaced perceptual bands (0..1)
            for (int b = 0; b < BandCount; b++)
            {
                float lo = BandLowBin[b];
                float hi = BandHighBin[b];
                float amp;

                if (hi - lo < 1.25f)
                {
                    // Fractional bin interpolation for smooth sub-bass resolution
                    float mid = Math.Clamp((lo + hi) * 0.5f, 0.5f, halfN - 2f);
                    int i0 = (int)mid;
                    float frac = mid - i0;
                    amp = _mag[i0] * (1f - frac) + _mag[i0 + 1] * frac;
                }
                else
                {
                    int iStart = Math.Clamp((int)MathF.Floor(lo), 1, halfN - 1);
                    int iEnd = Math.Clamp((int)MathF.Ceiling(hi), iStart, halfN - 1);
                    float sumSq = 0f;
                    float peak = 0f;
                    int cnt = 0;
                    for (int k = iStart; k <= iEnd; k++)
                    {
                        float m = _mag[k];
                        sumSq += m * m;
                        if (m > peak) peak = m;
                        cnt++;
                    }
                    float rms = MathF.Sqrt(sumSq / Math.Max(1, cnt));
                    amp = (peak * 0.65f) + (rms * 0.35f);
                }

                // Gentle pink-noise tilt compensation (+0 dB sub-bass -> +6 dB highs) so gunshots pop clearly
                float tiltBoost = 1f + (b / (float)BandCount) * 0.9f;
                float db = 20f * MathF.Log10(amp * tiltBoost + 1e-6f);
                // Map -56 dB .. -6 dB to 0.0 .. 1.0
                _rawBands[b] = Math.Clamp((db + 56f) / 50f, 0f, 1f);
            }

            // Update visual bands (instant attack, smooth release for crisp 60fps display)
            lock (_eqLock)
            {
                for (int b = 0; b < BandCount; b++)
                {
                    float raw = _rawBands[b];
                    _visBands[b] = raw >= _visBands[b]
                        ? (_visBands[b] * 0.25f + raw * 0.75f)
                        : (_visBands[b] * 0.84f + raw * 0.16f);
                }
            }

            // 5. Evaluate 2D Light & Heavy Frequency Zones independently
            var dsp = _getDsp();
            float heavyLevel = ComputeZoneEnergy(dsp.HeavyMinHz, dsp.HeavyMaxHz);
            float lightLevel = ComputeZoneEnergy(dsp.LightMinHz, dsp.LightMaxHz);

            LastHeavyLevel = heavyLevel;
            LastLightLevel = lightLevel;

            int heavyRes = _heavyTracker.Evaluate(heavyLevel, dsp.HeavyThreshold, dsp.SpikeRatio, dsp.ReArmDrop);
            int lightRes = _lightTracker.Evaluate(lightLevel, dsp.LightThreshold, dsp.SpikeRatio, dsp.ReArmDrop);

            if (heavyRes == 1)
            {
                Interlocked.Exchange(ref _lastHeavyTicks, DateTime.UtcNow.Ticks);
                TriggerCount++;
                _onHapticTriggered(dsp.HeavyWaveform, true);
            }
            else if (lightRes == 1)
            {
                Interlocked.Exchange(ref _lastLightTicks, DateTime.UtcNow.Ticks);
                TriggerCount++;
                _onHapticTriggered(dsp.LightWaveform, false);
            }
            else if (heavyRes == -1 || lightRes == -1)
            {
                Interlocked.Exchange(ref _lastFilteredTicks, DateTime.UtcNow.Ticks);
            }
        }

        private float ComputeZoneEnergy(int minHz, int maxHz)
        {
            float peak = 0f;
            float sum = 0f;
            int count = 0;

            for (int b = 0; b < BandCount; b++)
            {
                float hz = BandCenterHz[b];
                if (hz >= minHz && hz <= maxHz)
                {
                    float v = _rawBands[b];
                    if (v > peak) peak = v;
                    sum += v;
                    count++;
                }
            }

            if (count == 0)
            {
                // Narrow box: pick closest single band
                float mid = (minHz + maxHz) * 0.5f;
                int best = 0;
                float bestDiff = float.MaxValue;
                for (int b = 0; b < BandCount; b++)
                {
                    float d = MathF.Abs(BandCenterHz[b] - mid);
                    if (d < bestDiff) { bestDiff = d; best = b; }
                }
                return _rawBands[best];
            }

            float mean = sum / count;
            return (peak * 0.72f) + (mean * 0.28f);
        }

        private static async Task<(IAudioClient? Client, int Hr)> ActivateProcessLoopbackAsync(uint pid, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<(IAudioClient?, int)>();
            var handler = new CompletionHandler(tcs);

            var activateParams = new AUDIOCLIENT_ACTIVATION_PARAMS
            {
                ActivationType = 1,
                TargetProcessId = pid,
                ProcessLoopbackMode = 0
            };

            int size = Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>();
            IntPtr blobPtr = Marshal.AllocCoTaskMem(size);
            try
            {
                Marshal.StructureToPtr(activateParams, blobPtr, false);
                var prop = new PROPVARIANT { vt = 65, blobSize = (uint)size, blobData = blobPtr };
                var iid = typeof(IAudioClient).GUID;

                int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, ref prop, handler, out _);
                if (hr < 0) return (null, hr);

                using var reg = ct.Register(() => tcs.TrySetCanceled());
                return await tcs.Task;
            }
            finally
            {
                Marshal.FreeCoTaskMem(blobPtr);
            }
        }

        public void Dispose() => Stop();

        private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            private readonly TaskCompletionSource<(IAudioClient?, int)> _tcs;
            public CompletionHandler(TaskCompletionSource<(IAudioClient?, int)> tcs) => _tcs = tcs;

            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
            {
                op.GetActivateResult(out int hr, out object? unk);
                if (hr >= 0 && unk is IAudioClient client) _tcs.TrySetResult((client, hr));
                else _tcs.TrySetResult((null, hr));
            }
        }

        [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
        private static extern int ActivateAudioInterfaceAsync(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
            ref Guid riid,
            ref PROPVARIANT activationParams,
            IActivateAudioInterfaceCompletionHandler completionHandler,
            out IActivateAudioInterfaceAsyncOperation activationOperation);

        [StructLayout(LayoutKind.Sequential)]
        private struct AUDIOCLIENT_ACTIVATION_PARAMS
        {
            public int ActivationType;
            public uint TargetProcessId;
            public int ProcessLoopbackMode;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public uint blobSize;
            [FieldOffset(16)] public IntPtr blobData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
        private interface IAgileObject { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
        private interface IActivateAudioInterfaceCompletionHandler
        {
            void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
        private interface IActivateAudioInterfaceAsyncOperation
        {
            void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, [MarshalAs(UnmanagedType.LPStruct)] Guid AudioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig] int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }
    }
}
