using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace BBPet;

internal sealed partial class BluetoothMonitor(Configuration config, BatteryHistory history,
    Func<bool> save, Dispatcher dispatcher) : IDisposable
{
    private const string ConnectedProperty = "System.Devices.Aep.IsConnected";
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";
    private const int FailureLimit = 3;
    private const int ReadConcurrency = 4;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OfflineLifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan OnlineCacheLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ReadingCheckpointInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan UnsupportedInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SystemIdleThreshold = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WatcherRetryInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MinimumUsageGap = TimeSpan.FromMinutes(10);
    // Long enough to skip short dropouts and to read the battery of a device that just connected.
    private static readonly TimeSpan ConnectionSettleTime = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ReconnectQuietTime = TimeSpan.FromSeconds(15);

    private sealed record Endpoint(DeviceInformation Information, bool IsBle, DeviceWatcher Watcher);
    private sealed record DeviceGroup(string Id, string Name, bool Connected, string? ConnectedBleId, string[] Addresses);
    private sealed class WatcherState
    {
        public bool Enumerated { get; set; }
        public bool RestartPending { get; set; } = true;
    }

    private sealed class Reading
    {
        public int? Value { get; set; }
        public DateTimeOffset ReadAt { get; set; }
        public BatterySource Source { get; set; }
        public int Failures { get; set; }
        public DateTimeOffset NextAttempt { get; set; }
        public Task<int?>? Pending { get; set; }
    }

    private readonly Dictionary<string, Endpoint> endpoints = [];
    private readonly Dictionary<string, Reading> readings = [];
    private readonly Dictionary<DeviceWatcher, WatcherState> watchers = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private BluetoothState state = BluetoothState.Checking;
    private bool disposed;
    private DateTimeOffset watcherRetryAt;
    private bool dirty;
    private bool refreshAll;
    private readonly Dictionary<string, bool> announced = [];
    private readonly HashSet<string> settling = [];
    private DateTimeOffset quietUntil;

    public IReadOnlyList<BatteryDevice> Devices { get; private set; } = [];
    public BluetoothState State => state;
    public event Action<IReadOnlyList<BatteryDevice>, BluetoothState>? Changed;
    public event Action<BatteryDevice, int>? Alert;
    public event Action<BatteryDevice>? Charged;
    public event Action<BatteryDevice>? ConnectionChanged;

    public void Start(Func<bool> expanded)
    {
        QuietConnections();
        StartWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(true), isBle: false);
        StartWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), isBle: true);
        _ = PollAsync(expanded, lifetime.Token);
    }

    // Every device drops out and comes back when the computer wakes up or Bluetooth is turned on again.
    private void QuietConnections() => quietUntil = DateTimeOffset.UtcNow + ReconnectQuietTime;

    public void Resume()
    {
        QuietConnections();
        RequestRefresh();
    }

    public void RequestRefresh()
    {
        refreshAll = true;
        Wake();
    }

    private void Wake()
    {
        if (!disposed && wake.CurrentCount == 0)
            wake.Release();
    }

    private void StartWatcher(string selector, bool isBle)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(selector,
                [ConnectedProperty, ContainerProperty, AddressProperty], DeviceInformationKind.AssociationEndpoint);
            var status = new WatcherState();
            watcher.Added += (_, info) => QueueChange(() => endpoints[info.Id] = new(info, isBle, watcher));
            watcher.Updated += (_, update) => QueueChange(() =>
            {
                if (!endpoints.TryGetValue(update.Id, out var endpoint) || endpoint.Watcher != watcher)
                    return false;
                bool connected = IsConnected(endpoint.Information);
                bool paired = endpoint.Information.Pairing.IsPaired;
                string name = endpoint.Information.Name;
                string id = DeviceId(endpoint.Information);
                endpoint.Information.Update(update);
                return connected != IsConnected(endpoint.Information) ||
                    paired != endpoint.Information.Pairing.IsPaired || name != endpoint.Information.Name ||
                    id != DeviceId(endpoint.Information);
            });
            watcher.Removed += (_, update) => QueueChange(() =>
                endpoints.TryGetValue(update.Id, out var endpoint) && endpoint.Watcher == watcher && endpoints.Remove(update.Id));
            watcher.EnumerationCompleted += (_, _) => QueueChange(() =>
            {
                if (watcher.Status == DeviceWatcherStatus.EnumerationCompleted)
                    status.Enumerated = true;
            });
            watcher.Stopped += (_, _) => QueueChange(() =>
            {
                if (!CanStart(watcher))
                    return;
                status.Enumerated = false;
                status.RestartPending = true;
                RemoveEndpoints(watcher);
                Wake();
            });
            watchers.Add(watcher, status);
            watcher.Start();
            status.RestartPending = false;
        }
        catch (Exception error)
        {
            ConfigurationStore.Log("启动蓝牙设备监视失败", error);
        }
    }

    private static bool CanStart(DeviceWatcher watcher) =>
        watcher.Status is DeviceWatcherStatus.Created or DeviceWatcherStatus.Aborted or DeviceWatcherStatus.Stopped;

    private void RemoveEndpoints(DeviceWatcher watcher)
    {
        foreach (string id in endpoints.Where(entry => entry.Value.Watcher == watcher).Select(entry => entry.Key).ToArray())
            endpoints.Remove(id);
    }

    // Recover each watcher independently so a working Bluetooth transport keeps its devices.
    private void RestartStoppedWatchers()
    {
        var now = DateTimeOffset.UtcNow;
        if (now < watcherRetryAt)
            return;
        // Wait for the Stopped callback to drain the previous enumeration before starting again.
        var stopped = watchers.Where(entry => entry.Value.RestartPending && CanStart(entry.Key)).ToArray();
        if (stopped.Length == 0)
            return;
        watcherRetryAt = now + WatcherRetryInterval;
        foreach (var (watcher, status) in stopped)
        {
            RemoveEndpoints(watcher);
            try
            {
                watcher.Start();
                status.RestartPending = false;
            }
            catch (Exception error)
            {
                ConfigurationStore.Log("重新启动蓝牙设备监视失败", error);
            }
        }
    }

    private void QueueChange(Action change) => QueueChange(() =>
    {
        change();
        return true;
    });

    private void QueueChange(Func<bool> change) => dispatcher.BeginInvoke(() =>
    {
        if (disposed)
            return;
        if (change() && watchers.All(entry => entry.Value.Enumerated || CanStart(entry.Key)))
            Wake();
    });

    private async Task PollAsync(Func<bool> expanded, CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                bool forced = refreshAll;
                refreshAll = false;
                try { await RefreshAsync(forced, cancellation); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    state = BluetoothState.Unavailable;
                    Publish([]);
                    ConfigurationStore.Log("刷新蓝牙设备失败", error);
                }

                var options = config.Polling;
                int seconds = expanded() ? options.ExpandedIntervalSec : IsSystemIdle()
                    ? options.IdleIntervalSec : options.ActiveIntervalSec;
                var interval = TimeSpan.FromSeconds(seconds);
                if (watchers.Keys.Any(CanStart) && interval > WatcherRetryInterval)
                    interval = WatcherRetryInterval;
                await wake.WaitAsync(interval, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { ConfigurationStore.Log("蓝牙轮询意外终止", error); }
    }

    private async Task RefreshAsync(bool forced, CancellationToken cancellation)
    {
        RestartStoppedWatchers();
        state = await ReadAdapterStateAsync(cancellation);
        if (state != BluetoothState.Ready)
        {
            QuietConnections();
            if (state is BluetoothState.NoAdapter or BluetoothState.RadioOff)
                ObserveConnections(GroupDevices(forceOffline: true), DateTimeOffset.UtcNow);
            Publish([]);
            Flush();
            return;
        }

        var groups = GroupDevices();
        var now = DateTimeOffset.UtcNow;
        ObserveConnections(groups, now);
        Publish(groups);
        WatchConnections();
        var work = await ReadPropertiesAsync(groups, now, forced, cancellation);
        foreach (var batch in work.Chunk(ReadConcurrency))
            await Task.WhenAll(batch.Select(x => ReadDeviceAsync(x, cancellation)));

        cancellation.ThrowIfCancellationRequested();
        groups = GroupDevices();
        ObserveConnections(groups, DateTimeOffset.UtcNow);
        Publish(groups);
        WatchConnections();
        Flush();
    }

    private void WatchConnections()
    {
        bool quiet = DateTimeOffset.UtcNow < quietUntil;
        foreach (var device in Devices)
        {
            // The watchers report devices one after another at startup. Those are not new connections.
            if (quiet || !announced.TryGetValue(device.Id, out bool connected))
                announced[device.Id] = device.Connected;
            else if (connected != device.Connected && settling.Add(device.Id))
                _ = AnnounceAsync(device.Id);
        }
    }

    private async Task AnnounceAsync(string id)
    {
        try { await Task.Delay(ConnectionSettleTime, lifetime.Token); }
        catch (OperationCanceledException) { return; }
        settling.Remove(id);
        // The list is empty while Bluetooth is off. Turning it off should not report every device.
        if (Devices.FirstOrDefault(x => x.Id == id) is not { } device)
        {
            announced.Remove(id);
            return;
        }
        if (announced[id] == device.Connected)
            return;
        announced[id] = device.Connected;
        // BeginInvoke reports failures to the unhandled exception handler. This task would hide them.
        _ = dispatcher.BeginInvoke(() => ConnectionChanged?.Invoke(device));
    }

    private async Task<List<DeviceGroup>> ReadPropertiesAsync(DeviceGroup[] groups, DateTimeOffset now,
        bool forced, CancellationToken cancellation)
    {
        var gatt = new List<DeviceGroup>();
        if (!groups.Any(x => x.Connected))
            return gatt;

        WindowsBatteryProperties? properties = null;
        try { properties = await Task.Run(() => WindowsBatteryProperties.Capture(cancellation), cancellation); }
        catch (Exception error) when (error is not OperationCanceledException)
        { ConfigurationStore.Log("读取 Windows 电量属性失败", error); }

        foreach (var group in GroupDevices().Where(x => x.Connected))
        {
            if (properties?.Read(group.Id, group.Addresses) is int value)
                ApplyBattery(group, GetReading(group.Id), value, BatterySource.WindowsProperty);
            else if (group.ConnectedBleId is not null && ShouldAttempt(group.Id, now, forced))
                gatt.Add(group);
            else if (readings.TryGetValue(group.Id, out var reading))
                reading.Value = null;
        }
        return gatt;
    }

    private async Task<BluetoothState> ReadAdapterStateAsync(CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(ReadTimeout);
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(deadline.Token);
        if (adapter is null)
        {
            var radios = await Radio.GetRadiosAsync().AsTask(deadline.Token);
            var bluetooth = radios.FirstOrDefault(x => x.Kind == RadioKind.Bluetooth);
            if (bluetooth is null)
                return BluetoothState.NoAdapter;
            if (bluetooth.State != RadioState.On)
                return BluetoothState.RadioOff;
        }
        else
        {
            var current = await adapter.GetRadioAsync().AsTask(deadline.Token);
            if (current is { State: RadioState.Off or RadioState.Disabled })
                return BluetoothState.RadioOff;
        }
        if (watchers.Keys.All(CanStart))
            return BluetoothState.Unavailable;
        return watchers.Any(entry => entry.Value.Enumerated && !CanStart(entry.Key))
            ? BluetoothState.Ready : BluetoothState.Checking;
    }

    private DeviceGroup[] GroupDevices(bool forceOffline = false) => endpoints.Values
        .Where(x => x.Information.Pairing.IsPaired)
        .GroupBy(x => DeviceId(x.Information), StringComparer.Ordinal)
        .Select(group =>
        {
            var ble = group.FirstOrDefault(x => x.IsBle && IsConnected(x.Information));
            var named = group.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Information.Name));
            string name = config.Devices.Aliases.GetValueOrDefault(group.Key) ??
                named?.Information.Name ?? "蓝牙设备";
            return new DeviceGroup(group.Key, name, !forceOffline && group.Any(x => IsConnected(x.Information)),
                forceOffline ? null : ble?.Information.Id,
                group.Select(x => ReadAddress(x.Information)).OfType<string>().Distinct().ToArray());
        }).ToArray();

    private static string DeviceId(DeviceInformation info)
    {
        if (info.Properties.GetValueOrDefault(ContainerProperty) is Guid container && container != Guid.Empty)
            return container.ToString("D");
        return ReadAddress(info) ?? info.Id;
    }

    private static string? ReadAddress(DeviceInformation info) =>
        info.Properties.GetValueOrDefault(AddressProperty) is string { Length: > 0 } address
            ? address.Replace(":", "").Replace("-", "").ToUpperInvariant() : null;

    private static bool IsConnected(DeviceInformation info) =>
        info.Properties.GetValueOrDefault(ConnectedProperty) is true;

    private void ObserveConnections(DeviceGroup[] groups, DateTimeOffset now)
    {
        var cache = config.Devices.Cache;
        var alerts = new BatteryAlerts(config);
        foreach (var group in groups)
        {
            if (!config.Devices.Order.Contains(group.Id))
            {
                config.Devices.Order.Add(group.Id);
                dirty = true;
            }

            var previous = cache.GetValueOrDefault(group.Id);
            DateTimeOffset? disconnectedAt = group.Connected ? null : previous?.DisconnectedAt ?? now;
            var current = previous is null ? new DeviceCache(null, disconnectedAt)
                : previous with { DisconnectedAt = disconnectedAt };
            if (!group.Connected)
                current = WithLatestReadTime(group.Id, current);
            if (current != previous)
            {
                cache[group.Id] = current;
                dirty = true;
            }

            if (!group.Connected)
            {
                if (readings.TryGetValue(group.Id, out var reading))
                {
                    reading.Value = null;
                    if (previous is { DisconnectedAt: null })
                    {
                        reading.NextAttempt = default;
                        reading.Failures = 0;
                    }
                }
                dirty |= alerts.Disconnect(group.Id);
            }
        }

        foreach (var id in cache.Keys.Except(groups.Select(x => x.Id)).ToArray())
        {
            if (cache[id].DisconnectedAt is null)
            {
                cache[id] = WithLatestReadTime(id, cache[id] with { DisconnectedAt = now });
                dirty = true;
            }
            if (readings.TryGetValue(id, out var reading))
                reading.Value = null;
            dirty |= alerts.Disconnect(id);
        }
    }

    private DeviceCache WithLatestReadTime(string id, DeviceCache entry) =>
        readings.GetValueOrDefault(id) is { } reading && reading.ReadAt != default
            ? entry with { ReadAt = reading.ReadAt } : entry;

    private bool ShouldAttempt(string id, DateTimeOffset now, bool forced) =>
        !readings.TryGetValue(id, out var reading) ||
        (reading.Pending is not { IsCompleted: false } && (forced || now >= reading.NextAttempt));

    private Reading GetReading(string id)
    {
        if (!readings.TryGetValue(id, out var reading))
            readings[id] = reading = new();
        return reading;
    }

    private async Task ReadDeviceAsync(DeviceGroup group, CancellationToken cancellation)
    {
        if (!endpoints.TryGetValue(group.ConnectedBleId!, out var endpoint) ||
            !endpoint.Information.Pairing.IsPaired || !IsConnected(endpoint.Information))
            return;

        var reading = GetReading(group.Id);
        // Windows may finish a GATT request after the app's deadline. Keep the task so
        // the next refresh cannot queue another request for the same device meanwhile.
        var task = GattBattery.ReadAsync(endpoint.Information.Id, ReadTimeout, cancellation);
        reading.Pending = task;
        int? value = null;
        try { value = await task.WaitAsync(ReadTimeout, cancellation); }
        catch (TimeoutException) { ConfigurationStore.Log("GATT 电量读取超时"); }
        cancellation.ThrowIfCancellationRequested();

        if (!endpoints.TryGetValue(endpoint.Information.Id, out var latest) ||
            !IsConnected(latest.Information) || !latest.Information.Pairing.IsPaired)
            return;

        if (value is int battery)
        {
            ApplyBattery(group, reading, battery, BatterySource.Gatt);
        }
        else
        {
            reading.Value = null;
            reading.Failures = Math.Min(FailureLimit, reading.Failures + 1);
            if (reading.Failures >= FailureLimit)
                reading.NextAttempt = DateTimeOffset.UtcNow + UnsupportedInterval;
        }
    }

    private void ApplyBattery(DeviceGroup group, Reading reading, int value, BatterySource source)
    {
        var now = DateTimeOffset.UtcNow;
        reading.Value = value;
        reading.ReadAt = now;
        reading.Source = source;
        reading.Failures = 0;
        reading.NextAttempt = default;
        // Usage changes with every reading. The checkpoint below decides when it is written.
        var longestGap = TimeSpan.FromSeconds(2 * Math.Max(config.Polling.ActiveIntervalSec, config.Polling.IdleIntervalSec));
        if (longestGap < MinimumUsageGap)
            longestGap = MinimumUsageGap;
        config.Usage[group.Id] = BatteryUsage.Observe(config.Usage.GetValueOrDefault(group.Id), value, source, now, longestGap);
        history.Observe(group.Id, value, now, longestGap);
        // Keep exact reading time in memory without rewriting the config on every fast poll.
        if (!config.Devices.Cache.TryGetValue(group.Id, out var previous) || previous.LastBattery != value ||
            previous.DisconnectedAt is not null || previous.Source != source ||
            previous.ReadAt is not { } priorRead || now - priorRead >= ReadingCheckpointInterval)
        {
            config.Devices.Cache[group.Id] = new(value, null, source, now);
            dirty = true;
        }
        var alerts = new BatteryAlerts(config);
        var full = alerts.ObserveFull(group.Id, value);
        dirty |= full.Changed;
        if (full.Full)
        {
            Flush();
            Charged?.Invoke(new(group.Id, group.Name, true, value, now, source));
        }
        var result = alerts.Observe(group.Id, value, now);
        dirty |= result.Changed;
        if (result.Threshold is int threshold)
        {
            Flush();
            Alert?.Invoke(new(group.Id, group.Name, true, value, now, source,
                Remaining: config.Usage[group.Id].Remaining(value)), threshold);
        }
    }

    private void Publish(DeviceGroup[] groups)
    {
        var now = DateTimeOffset.UtcNow;
        var byId = groups.ToDictionary(x => x.Id);
        Devices = config.Devices.Order.Concat(byId.Keys).Distinct().Where(byId.ContainsKey).Select(id =>
        {
            var group = byId[id];
            var entry = config.Devices.Cache.GetValueOrDefault(group.Id);
            var reading = readings.GetValueOrDefault(id);
            if (group.Connected && reading is { Value: int value })
                return new BatteryDevice(id, group.Name, true, value, reading.ReadAt, reading.Source,
                    Remaining: config.Usage.GetValueOrDefault(id)?.Remaining(value));
            if (entry?.LastBattery is int cached)
            {
                var last = WithLatestReadTime(id, entry);
                bool usable = group.Connected
                    ? last.ReadAt is DateTimeOffset readAt && now - readAt < OnlineCacheLifetime
                    // Use the reading time: DisconnectedAt restarts if the device went offline while BBPet was closed.
                    : (last.ReadAt ?? last.DisconnectedAt) is DateTimeOffset recorded && now - recorded < OfflineLifetime;
                if (usable)
                    return new BatteryDevice(id, group.Name, group.Connected, cached, last.ReadAt, last.Source, IsCached: true);
            }
            return new BatteryDevice(id, group.Name, group.Connected, null);
        }).ToArray();
        Changed?.Invoke(Devices, state);
    }

    public void RefreshView()
    {
        if (state == BluetoothState.Ready)
            Publish(GroupDevices());
    }

    private void Flush()
    {
        if (dirty && save())
            dirty = false;
        history.SaveWhenDue(DateTimeOffset.UtcNow);
    }

    public void Dispose()
    {
        disposed = true;
        lifetime.Cancel();
        foreach (var watcher in watchers.Keys)
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                watcher.Stop();
        }
    }

    private static bool IsSystemIdle()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) &&
            unchecked((uint)Environment.TickCount - info.Tick) >= SystemIdleThreshold.TotalMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Tick;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput info);
}
