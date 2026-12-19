using System.Runtime.InteropServices;

namespace Fleck;

/// <summary>
/// Saf yerel Windows Core Audio (WASAPI Loopback) ses kaydedicisi.
/// Harici DLL, gömülü binary veya çalışma zamanı Assembly.Load kullanmaz; doğrudan Windows'un yerleşik ses API'siyle kayıpsız WAV yazar.
/// </summary>
internal sealed class WasapiLoopbackRecorder : IDisposable
{
    private const int eRender = 0;
    private const int eMultimedia = 1;
    private const uint CLSCTX_ALL = 23;
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x00000002;

    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, ref Guid audioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint numFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    private readonly string outputPath;
    private readonly ManualResetEventSlim stopEvent = new(false);
    private readonly ManualResetEventSlim readyEvent = new(false);
    private Thread? captureThread;
    private Exception? startError;
    private volatile bool disposed;

    public event Action<Exception?>? RecordingStopped;

    public WasapiLoopbackRecorder(string wavPath)
    {
        outputPath = wavPath;
    }

    public void Start()
    {
        captureThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "FleckWasapiCapture"
        };
        captureThread.SetApartmentState(ApartmentState.MTA);
        captureThread.Start();

        readyEvent.Wait(4000);
        if (startError != null)
            throw startError;
    }

    public void Stop()
    {
        stopEvent.Set();
    }

    private void CaptureLoop()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        IntPtr pwfx = IntPtr.Zero;
        FileStream? fs = null;
        long dataSizePos = 0;
        long dataBytesWritten = 0;
        bool started = false;
        Exception? runtimeError = null;

        try
        {
            var enumType = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator)
                ?? throw new InvalidOperationException("Windows Core Audio enumerator not available.");
            enumerator = (IMMDeviceEnumerator)(Activator.CreateInstance(enumType)
                ?? throw new InvalidOperationException("Could not create audio device enumerator."));

            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device));

            Guid iidClient = IID_IAudioClient;
            Marshal.ThrowExceptionForHR(device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out object clientObj));
            audioClient = (IAudioClient)clientObj;

            Marshal.ThrowExceptionForHR(audioClient.GetMixFormat(out pwfx));
            if (pwfx == IntPtr.Zero)
                throw new InvalidOperationException("Could not read default audio mix format.");

            ushort formatTag = (ushort)Marshal.ReadInt16(pwfx, 0);
            ushort blockAlign = (ushort)Marshal.ReadInt16(pwfx, 12);
            ushort cbSize = (ushort)Marshal.ReadInt16(pwfx, 16);
            int fmtChunkSize = formatTag == 1 ? 16 : 18 + cbSize;
            byte[] fmtBytes = new byte[fmtChunkSize];
            Marshal.Copy(pwfx, fmtBytes, 0, fmtChunkSize);

            // 100 ms paylaşımlı loopback tamponu
            const long bufferDuration100Ns = 1_000_000;
            Guid sessionGuid = Guid.Empty;
            Marshal.ThrowExceptionForHR(audioClient.Initialize(
                AUDCLNT_SHAREMODE_SHARED,
                AUDCLNT_STREAMFLAGS_LOOPBACK,
                bufferDuration100Ns,
                0,
                pwfx,
                ref sessionGuid));

            Guid iidCapture = IID_IAudioCaptureClient;
            Marshal.ThrowExceptionForHR(audioClient.GetService(ref iidCapture, out object captureObj));
            captureClient = (IAudioCaptureClient)captureObj;

            fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
            WriteWavHeader(fs, fmtBytes, out dataSizePos);

            Marshal.ThrowExceptionForHR(audioClient.Start());
            started = true;
            readyEvent.Set();

            byte[] scratch = new byte[65536];
            while (!stopEvent.IsSet)
            {
                DrainPackets(captureClient, blockAlign, fs, ref scratch, ref dataBytesWritten);
                stopEvent.Wait(10);
            }

            // Durdurmadan önce son paketleri eksiksiz al
            DrainPackets(captureClient, blockAlign, fs, ref scratch, ref dataBytesWritten);
            audioClient.Stop();
        }
        catch (Exception ex)
        {
            if (!started)
            {
                startError = ex;
                readyEvent.Set();
            }
            else
            {
                runtimeError = ex;
            }
        }
        finally
        {
            if (fs != null)
            {
                try
                {
                    PatchWavHeader(fs, dataSizePos, dataBytesWritten);
                    fs.Flush();
                }
                catch { }
                fs.Dispose();
            }

            if (pwfx != IntPtr.Zero) Marshal.FreeCoTaskMem(pwfx);
            ReleaseCom(captureClient);
            ReleaseCom(audioClient);
            ReleaseCom(device);
            ReleaseCom(enumerator);

            if (started)
                RecordingStopped?.Invoke(runtimeError);
        }
    }

    private static void DrainPackets(
        IAudioCaptureClient captureClient,
        int blockAlign,
        FileStream fs,
        ref byte[] scratch,
        ref long totalBytes)
    {
        while (true)
        {
            Marshal.ThrowExceptionForHR(captureClient.GetNextPacketSize(out uint packetFrames));
            if (packetFrames == 0) break;

            Marshal.ThrowExceptionForHR(captureClient.GetBuffer(
                out IntPtr dataPtr,
                out uint numFrames,
                out uint flags,
                out _,
                out _));

            try
            {
                int byteCount = checked((int)numFrames * blockAlign);
                if (byteCount > 0)
                {
                    if (scratch.Length < byteCount)
                        scratch = new byte[byteCount];

                    if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero)
                        Array.Clear(scratch, 0, byteCount);
                    else
                        Marshal.Copy(dataPtr, scratch, 0, byteCount);

                    fs.Write(scratch, 0, byteCount);
                    totalBytes += byteCount;
                }
            }
            finally
            {
                captureClient.ReleaseBuffer(numFrames);
            }
        }
    }

    private static void WriteWavHeader(FileStream fs, byte[] fmtBytes, out long dataSizePos)
    {
        using var bw = new BinaryWriter(fs, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write(new[] { 'R', 'I', 'F', 'F' });
        bw.Write((uint)0); // RIFF boyut yeri (kapatılırken yazılır)
        bw.Write(new[] { 'W', 'A', 'V', 'E' });
        bw.Write(new[] { 'f', 'm', 't', ' ' });
        bw.Write((uint)fmtBytes.Length);
        bw.Write(fmtBytes);
        bw.Write(new[] { 'd', 'a', 't', 'a' });
        dataSizePos = fs.Position;
        bw.Write((uint)0); // data boyut yeri (kapatılırken yazılır)
    }

    private static void PatchWavHeader(FileStream fs, long dataSizePos, long dataBytes)
    {
        uint clampedData = (uint)Math.Min(dataBytes, uint.MaxValue - 64);
        uint riffSize = (uint)Math.Min(fs.Length - 8, uint.MaxValue);

        using var bw = new BinaryWriter(fs, System.Text.Encoding.ASCII, leaveOpen: true);
        fs.Seek(4, SeekOrigin.Begin);
        bw.Write(riffSize);
        fs.Seek(dataSizePos, SeekOrigin.Begin);
        bw.Write(clampedData);
    }

    private static void ReleaseCom(object? comObj)
    {
        if (comObj != null && Marshal.IsComObject(comObj))
        {
            try { Marshal.ReleaseComObject(comObj); } catch { }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stopEvent.Set();
        try { captureThread?.Join(800); } catch { }
        stopEvent.Dispose();
        readyEvent.Dispose();
    }
}
