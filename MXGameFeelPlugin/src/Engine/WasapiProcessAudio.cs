using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Loupedeck.MXGameFeelPlugin.Settings;

namespace Loupedeck.MXGameFeelPlugin.Engine
{
    public sealed class WasapiProcessAudio : IDisposable
    {
        private CancellationTokenSource? _cts;
        private Task? _captureTask;
        private uint _currentPid;

        private float _lowPassState;
        private float _rollingEnergy = 0.01f;
        private float[] _sampleBuffer = Array.Empty<float>();

        private readonly Func<HapticConfig> _getConfig;
        private readonly Action<string> _onHapticTriggered;

        public WasapiProcessAudio(Func<HapticConfig> getConfig, Action<string> onHapticTriggered)
        {
            _getConfig = getConfig;
            _onHapticTriggered = onHapticTriggered;
        }

        public void AttachToProcess(uint pid)
        {
            if (_currentPid == pid && _captureTask is { IsCompleted: false }) return;
            Stop();
            _currentPid = pid;
            _lowPassState = 0f;
            _rollingEnergy = 0.01f;
            _cts = new CancellationTokenSource();
            _captureTask = Task.Run(() => CaptureLoopAsync(pid, _cts.Token));
        }

        public void Stop()
        {
            _cts?.Cancel();
            _currentPid = 0;
        }

        private async Task CaptureLoopAsync(uint pid, CancellationToken ct)
        {
            IAudioClient? audioClient = null;
            IAudioCaptureClient? captureClient = null;

            try
            {
                audioClient = await ActivateProcessLoopbackAsync(pid, ct);
                if (audioClient == null) return;

                var format = new WAVEFORMATEX
                {
                    wFormatTag = 3, // WAVE_FORMAT_IEEE_FLOAT
                    nChannels = 2,
                    nSamplesPerSec = 48000,
                    wBitsPerSample = 32,
                    nBlockAlign = 8,
                    nAvgBytesPerSec = 48000 * 8,
                    cbSize = 0
                };

                var fmtPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WAVEFORMATEX>());
                try
                {
                    Marshal.StructureToPtr(format, fmtPtr, false);
                    int hr = audioClient.Initialize(
                        0,          // AUDCLNT_SHAREMODE_SHARED
                        0x00020000, // AUDCLNT_STREAMFLAGS_LOOPBACK
                        200_000,    // 20ms buffer (100ns units)
                        0,
                        fmtPtr,
                        Guid.Empty);
                    Marshal.ThrowExceptionForHR(hr);
                }
                finally { Marshal.FreeCoTaskMem(fmtPtr); }

                var iidCapture = typeof(IAudioCaptureClient).GUID;
                Marshal.ThrowExceptionForHR(audioClient.GetService(ref iidCapture, out object capObj));
                captureClient = (IAudioCaptureClient)capObj;

                Marshal.ThrowExceptionForHR(audioClient.Start());

                while (!ct.IsCancellationRequested)
                {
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
                        }
                        finally
                        {
                            captureClient.ReleaseBuffer(framesAvailable);
                        }
                        captureClient.GetNextPacketSize(out packetFrames);
                    }
                    await Task.Delay(8, ct);
                }
            }
            catch { /* Process exited or audio session unavailable */ }
            finally
            {
                try { audioClient?.Stop(); } catch { }
                if (captureClient != null && OperatingSystem.IsWindows()) { Marshal.ReleaseComObject(captureClient); }
                if (audioClient != null && OperatingSystem.IsWindows()) { Marshal.ReleaseComObject(audioClient); }
            }
        }

        private void ProcessFloatStereo(IntPtr dataPtr, int frames)
        {
            var cfg = _getConfig();
            if (cfg.Engine == EngineMode.TelemetryOnly) return;

            float threshold = cfg.Sensitivity switch
            {
                SensitivityLevel.Low  => 0.38f,
                SensitivityLevel.High => 0.14f,
                _                     => 0.25f
            };

            float alpha = cfg.Profile == HapticProfile.FPS ? 0.08f : 0.04f; // FPS lets slightly higher punch through
            int totalSamples = frames * 2;
            if (_sampleBuffer.Length < totalSamples) _sampleBuffer = new float[totalSamples];
            Marshal.Copy(dataPtr, _sampleBuffer, 0, totalSamples);
            float sumSq = 0f;

            for (int i = 0; i < totalSamples; i += 2)
            {
                float mono = (_sampleBuffer[i] + _sampleBuffer[i + 1]) * 0.5f;
                _lowPassState += alpha * (mono - _lowPassState);
                sumSq += _lowPassState * _lowPassState;
            }

            float rms = MathF.Sqrt(sumSq / Math.Max(1, frames));
            float spike = rms / MathF.Max(_rollingEnergy, 0.004f);
            _rollingEnergy = (_rollingEnergy * 0.92f) + (rms * 0.08f);

            if (rms > threshold * 1.55f && spike > 2.1f)
            {
                var heavyEvent = cfg.Profile == HapticProfile.Subtle ? "game_impact_light" : "game_impact_heavy";
                _onHapticTriggered(heavyEvent);
            }
            else if (rms > threshold && spike > 1.65f)
            {
                var lightEvent = cfg.Profile switch
                {
                    HapticProfile.FPS    => "game_recoil",
                    HapticProfile.Racing => "game_rumble_pulse",
                    HapticProfile.Subtle => "game_impact_light",
                    _                    => "game_recoil"
                };
                _onHapticTriggered(lightEvent);
            }
        }

        private static async Task<IAudioClient?> ActivateProcessLoopbackAsync(uint pid, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<IAudioClient?>();
            var handler = new CompletionHandler(tcs);

            var activateParams = new AUDIOCLIENT_ACTIVATION_PARAMS
            {
                ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
                TargetProcessId = pid,
                ProcessLoopbackMode = 0 // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
            };

            int size = Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>();
            IntPtr blobPtr = Marshal.AllocCoTaskMem(size);
            try
            {
                Marshal.StructureToPtr(activateParams, blobPtr, false);
                var prop = new PROPVARIANT { vt = 65 /* VT_BLOB */, blobSize = (uint)size, blobData = blobPtr };
                var iid = typeof(IAudioClient).GUID;

                int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, ref prop, handler, out _);
                Marshal.ThrowExceptionForHR(hr);

                using var reg = ct.Register(() => tcs.TrySetCanceled());
                return await tcs.Task;
            }
            finally
            {
                Marshal.FreeCoTaskMem(blobPtr);
            }
        }

        public void Dispose() => Stop();

        private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler
        {
            private readonly TaskCompletionSource<IAudioClient?> _tcs;
            public CompletionHandler(TaskCompletionSource<IAudioClient?> tcs) => _tcs = tcs;

            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
            {
                op.GetActivateResult(out int hr, out object? unk);
                if (hr >= 0 && unk is IAudioClient client) _tcs.TrySetResult(client);
                else _tcs.TrySetResult(null);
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


