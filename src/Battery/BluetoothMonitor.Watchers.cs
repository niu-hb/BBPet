using Windows.Devices.Enumeration;

namespace BBPet;

// Follows paired devices as Windows adds, changes and removes them.
internal sealed partial class BluetoothMonitor
{
    private void StartWatcher(string selector, bool isBle)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(selector,
                [ConnectedProperty, ContainerProperty, AddressProperty, .. DeviceTypes.Properties],
                DeviceInformationKind.AssociationEndpoint);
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
                var type = DeviceTypes.Identify(endpoint.Information);
                endpoint.Information.Update(update);
                return connected != IsConnected(endpoint.Information) ||
                    paired != endpoint.Information.Pairing.IsPaired || name != endpoint.Information.Name ||
                    id != DeviceId(endpoint.Information) || type != DeviceTypes.Identify(endpoint.Information);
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
}
