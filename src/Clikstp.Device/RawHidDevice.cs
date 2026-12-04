using HidSharp;
using Clikstp.Core;

namespace Clikstp.Device;

/// <summary>
/// Finds the Megalodon by its QMK Raw HID usage (page 0xFF60, usage 0x61), reads packets on a
/// background thread, and reconnects if the pad is unplugged and plugged back in.
/// </summary>
public sealed class RawHidDevice : IDisposable
{
    /// <summary>Usage page 0xFF60 and usage 0x61: QMK's Raw HID defaults.</summary>
    public const uint RawHidUsage = 0xFF600061;

    private readonly int? _vendorId;
    private readonly int? _productId;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;
    private volatile HidStream? _stream;
    private volatile int _outputLength;
    private readonly object _writeLock = new();
    private bool _connected;

    /// <param name="vendorId">Optional filter. The Megalodon reported VID D010, PID 1601 on your machine.</param>
    public RawHidDevice(int? vendorId = null, int? productId = null)
    {
        _vendorId = vendorId;
        _productId = productId;
    }

    public event Action<DeviceInput>? InputReceived;

    /// <summary>The pad changed layer (normal or FD), or told a newly connected app which one it's in.</summary>
    public event Action<PadLayer>? LayerChanged;
    public event Action<bool>? ConnectionChanged;

    public bool IsConnected => _connected;

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "ClikstpRawHid" };
        _thread.Start();
    }

    private void Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HidDevice? device = Find();
            if (device is null || !device.TryOpen(out HidStream stream))
            {
                Wait(1000);
                continue;
            }

            using (stream)
            {
                _outputLength = device.GetMaxOutputReportLength();
                _stream = stream;
                SetConnected(true);
                try { ReadLoop(device, stream); }
                catch (Exception) when (!_cts.IsCancellationRequested) { /* unplugged or read failed: reconnect */ }
                finally
                {
                    _stream = null;
                    SetConnected(false);
                }
            }

            Wait(500);
        }
    }

    private void ReadLoop(HidDevice device, HidStream stream)
    {
        stream.ReadTimeout = Timeout.Infinite;
        var buf = new byte[device.GetMaxInputReportLength()];

        // Raw HID reports are 32 bytes. Windows prepends a report-ID byte, so the buffer is 33.
        int offset = buf.Length > 32 ? 1 : 0;

        while (!_cts.IsCancellationRequested)
        {
            int n = stream.Read(buf);
            if (n <= offset) continue;

            var report = buf.AsSpan(offset, n - offset);
            if (HidProtocol.TryParse(report, out var input))
                InputReceived?.Invoke(input);
            else if (HidProtocol.TryParseLayer(report, out var layer))
                LayerChanged?.Invoke(layer);
        }
    }

    /// <summary>
    /// Sends one 32-byte packet to the pad (display text, heartbeat). Returns false if the pad isn't connected or the
    /// write failed; callers don't need to care, the next update simply tries again.
    /// </summary>
    public bool Send(ReadOnlySpan<byte> packet)
    {
        var stream = _stream;
        int length = _outputLength;
        if (stream is null || length <= 0) return false;

        // As with reads, Windows wants a leading report-ID byte (0) when the report is 33 bytes long.
        var buf = new byte[length];
        int offset = length > HidProtocol.PacketSize ? 1 : 0;
        packet[..Math.Min(packet.Length, length - offset)].CopyTo(buf.AsSpan(offset));

        try
        {
            lock (_writeLock) stream.Write(buf);
            return true;
        }
        catch (Exception)
        {
            return false;   // unplugged mid-write; the read loop notices and reconnects
        }
    }

    private HidDevice? Find() =>
        DeviceList.Local.GetHidDevices().FirstOrDefault(d =>
        {
            if (_vendorId is { } v && d.VendorID != v) return false;
            if (_productId is { } p && d.ProductID != p) return false;
            try
            {
                return d.GetReportDescriptor().DeviceItems
                    .Any(i => i.Usages.GetAllValues().Contains(RawHidUsage));
            }
            catch
            {
                return false;   // some devices refuse descriptor reads
            }
        });

    private void SetConnected(bool value)
    {
        if (_connected == value) return;
        _connected = value;
        ConnectionChanged?.Invoke(value);
    }

    private void Wait(int ms) => _cts.Token.WaitHandle.WaitOne(ms);

    public void Dispose()
    {
        _cts.Cancel();
        try { _stream?.Dispose(); } catch { }   // unblocks a pending Read
        _thread?.Join(2000);
        _cts.Dispose();
    }
}
