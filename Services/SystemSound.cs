using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WPFWebApp.Services;

/// <summary>
/// Copies what the PC is playing to a stream, as 48 kHz stereo 32-bit float, using Windows' loopback capture.
/// </summary>
public static class SystemSound
{
    public const int Rate = 48000;
    public const int Channels = 2;
    private const int FrameSize = Channels * sizeof(float);

    /// <summary>Runs on its own thread until cancelled or the stream closes.</summary>
    public static Thread CopyTo(Stream to, CancellationToken stop)
    {
        var thread = new Thread(() =>
        {
            try
            {
                Copy(to, stop);
            }
            catch (Exception exception) when (exception is IOException or COMException or ObjectDisposedException)
            {
                // The encoder has gone, or there is no sound device to listen to.
            }
        })
        { IsBackground = true };
        thread.Start();
        return thread;
    }

    private static void Copy(Stream to, CancellationToken stop)
    {
        const int render = 0, console = 0, allContexts = 23;
        const uint loopback = 0x00020000, convert = 0x80000000, goodQuality = 0x08000000;

        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(render, console, out var device));
        var id = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref id, allContexts, IntPtr.Zero, out var activated));
        var client = (IAudioClient)activated;

        var format = new WaveFormat
        {
            Tag = 3, // IEEE float
            Channels = Channels,
            SamplesPerSecond = Rate,
            BytesPerSecond = Rate * FrameSize,
            BlockAlign = FrameSize,
            BitsPerSample = 32
        };
        Marshal.ThrowExceptionForHR(client.Initialize(0, loopback | convert | goodQuality, 10_000_000, 0, ref format, IntPtr.Zero));
        id = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref id, out var service));
        var capture = (IAudioCaptureClient)service;
        Marshal.ThrowExceptionForHR(client.Start());

        var clock = Stopwatch.StartNew();
        long written = 0;
        var buffer = new byte[Rate * FrameSize];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                while (capture.GetNextPacketSize(out var next) == 0 && next > 0)
                {
                    Marshal.ThrowExceptionForHR(capture.GetBuffer(out var data, out var frames, out var flags, out _, out _));
                    var length = Math.Min((int)frames * FrameSize, buffer.Length);
                    if ((flags & 2) != 0) // silent
                        Array.Clear(buffer, 0, length);
                    else
                        Marshal.Copy(data, buffer, 0, length);
                    Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(frames));
                    to.Write(buffer, 0, length);
                    written += length / FrameSize;
                }

                // Windows sends nothing while nothing plays, and the encoder would wait for it.
                var missing = (long)(clock.Elapsed.TotalSeconds * Rate) - written - Rate / 5;
                if (missing > 0)
                {
                    var length = (int)Math.Min(missing, Rate) * FrameSize;
                    Array.Clear(buffer, 0, length);
                    to.Write(buffer, 0, length);
                    written += length / FrameSize;
                }

                Thread.Sleep(10);
            }
        }
        finally
        {
            client.Stop();
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public int SamplesPerSecond;
        public int BytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Extra;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    // Methods must stay in this order, including the unused ones.
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, ref WaveFormat format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
