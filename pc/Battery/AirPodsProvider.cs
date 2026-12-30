using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

namespace Panel.Battery;

/// <summary>
/// AirPods battery from Apple "proximity pairing" BLE advertisements (manufacturer 0x004C, type 0x07).
/// Windows does not expose it; AirPodsDesktop and OpenPods read it the same way.
/// Values come in 10% steps. Only shown while the AirPods are connected to this PC (to ignore other people's pods).
/// </summary>
public sealed class AirPodsProvider : IBatteryProvider
{
    const ushort Apple = 0x004C;
    readonly BluetoothLEAdvertisementWatcher _watcher;
    readonly object _lock = new();
    BatteryReading? _last;
    short _lastRssi;
    ushort? _pairedModel; // model id of AirPods paired with this PC (from PnP PID), e.g. 0x2014 = AirPods Pro 2
    string _name = "AirPods";
    DateTime _lastConnCheck;
    bool _connected;

    public string Name => _name;
    public DeviceKind Kind => DeviceKind.Headset;

    public AirPodsProvider()
    {
        _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        _watcher.Received += OnAdv;
        try
        {
            _watcher.Start();
        }
        catch (Exception e)
        {
            BLog.Write("BLE watcher: " + e.Message);
        }
    }

    void OnAdv(BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        foreach (var m in e.Advertisement.ManufacturerData)
        {
            if (m.CompanyId != Apple || m.Data.Length < 9)
                continue;
            var d = new byte[m.Data.Length];
            using (var r = Windows.Storage.Streams.DataReader.FromBuffer(m.Data)) r.ReadBytes(d);
            if (d[0] != 0x07 || d[1] < 0x19 - 2 || d[2] != 0x01)
                continue;                                // proximity pairing message
            ushort model = (ushort)(d[3] | (d[4] << 8)); // little endian, e.g. 14 20 -> 0x2014
            BLog.Write($"apple adv rssi={e.RawSignalStrengthInDBm} model={model:X4} paired={_pairedModel:X4} {Hid.Hex(d, 12)}");
            if (_pairedModel.HasValue && model != _pairedModel.Value)
                continue;
            if (e.RawSignalStrengthInDBm < -80)
                continue; // too far away -> probably not ours

            byte status = d[5];
            bool flip = (status & 0x20) == 0; // which pod is broadcasting
            int a = d[6] >> 4, b = d[6] & 0x0F;
            int left = flip ? b : a, right = flip ? a : b;
            int caseB = d[7] & 0x0F, chg = d[7] >> 4;
            bool chL = (chg & (flip ? 0b10 : 0b01)) != 0;
            bool chR = (chg & (flip ? 0b01 : 0b10)) != 0;
            bool chC = (chg & 0b100) != 0;

            static int ? Pct(int v) => v <= 10 ? v * 10 : null; // 15 = unknown / not in range
            var l = Pct(left);
            var rr = Pct(right);
            var c = Pct(caseB);
            var pods = new[] { l, rr }.Where(x => x.HasValue).Select(x => x!.Value).ToList();
            if (pods.Count == 0)
                continue;

            string F(int? v, bool ch) => v.HasValue ? $"{v}%{(ch ? " ⚡" : "")}" : "—";
            var reading = new BatteryReading(pods.Min(), (l.HasValue && chL) || (rr.HasValue && chR),
                                             $"L {F(l, chL)}   P {F(rr, chR)}   Etui {F(c, chC)}");

            lock (_lock)
            {
                // Prefer the strongest signal when several pods are around.
                if (_last == null || (DateTime.Now - _last.Time).TotalSeconds > 20 || e.RawSignalStrengthInDBm >= _lastRssi - 5)
                {
                    _last = reading;
                    _lastRssi = e.RawSignalStrengthInDBm;
                }
            }
        }
    }

    public BatteryReading? Poll()
    {
        if ((DateTime.Now - _lastConnCheck).TotalSeconds > 30)
            RefreshConnection();
        if (!_connected)
            return null;
        lock (_lock)
        {
            if (_last == null || (DateTime.Now - _last.Time).TotalMinutes > 3)
                return null;
            return _last;
        }
    }

    void RefreshConnection()
    {
        _lastConnCheck = DateTime.Now;
        try
        {
            // Classic BT devices paired with the PC whose name contains "AirPods".
            var sel = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var list = DeviceInformation.FindAllAsync(sel).AsTask().GetAwaiter().GetResult();
            _connected = false;
            foreach (var di in list.Where(x => x.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)))
            {
                using var dev = BluetoothDevice.FromIdAsync(di.Id).AsTask().GetAwaiter().GetResult();
                if (dev == null)
                    continue;
                if (dev.ConnectionStatus == BluetoothConnectionStatus.Connected)
                {
                    _connected = true;
                    _name = dev.Name;
                    _pairedModel ??= ModelFromPnp(dev.BluetoothAddress);
                    break;
                }
            }
            if (_watcher.Status is BluetoothLEAdvertisementWatcherStatus.Stopped or BluetoothLEAdvertisementWatcherStatus.Aborted)
                _watcher.Start();
        }
        catch (Exception e)
        {
            BLog.Write("airpods conn: " + e.Message);
        }
    }

    /// <summary>Apple model id from the BTHENUM hardware id, e.g. "..._VID&0001004C_PID&2014" -> 0x2014.</summary>
    static ushort? ModelFromPnp(ulong addr)
    {
        try
        {
            var mac = addr.ToString("X12");
            var list = DeviceInformation
                           .FindAllAsync($"System.Devices.InterfaceClassGuid:=\"{{0000110b-0000-1000-8000-00805f9b34fb}}\"", null,
                                         DeviceInformationKind.DeviceInterface)
                           .AsTask()
                           .GetAwaiter()
                           .GetResult();
            foreach (var di in list)
            {
                var id = di.Id.ToUpperInvariant();
                if (!id.Contains(mac))
                    continue;
                var i = id.IndexOf("PID&", StringComparison.Ordinal);
                if (i >= 0 && ushort.TryParse(id.AsSpan(i + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out var pid))
                    return pid;
            }
        }
        catch
        {
        }
        return null;
    }

    public void Dispose()
    {
        try
        {
            _watcher.Stop();
        }
        catch
        {
        }
    }
}
