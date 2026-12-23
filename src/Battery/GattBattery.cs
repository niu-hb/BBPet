using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace BBPet;

// Reads the standard battery service of a connected BLE device.
internal static class GattBattery
{
    private const byte MaximumPercent = 100;
    private const uint BatteryPayloadLength = 1;

    public static async Task<int?> ReadAsync(string endpointId, TimeSpan timeout, CancellationToken cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var device = await BluetoothLEDevice.FromIdAsync(endpointId).AsTask(cancellation);
            if (device is null || !CanRead())
                return null;

            var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached)
                .AsTask(cancellation);
            try
            {
                if (services.Status != GattCommunicationStatus.Success)
                    return null;
                foreach (var service in services.Services)
                {
                    if (!CanRead())
                        return null;
                    int? result = await ReadServiceAsync(service, CanRead, cancellation);
                    if (result.HasValue)
                        return result;
                }
                return null;
            }
            finally
            {
                foreach (var service in services.Services)
                    service.Dispose();
            }

            bool CanRead() => Stopwatch.GetElapsedTime(started) < timeout &&
                device.ConnectionStatus == BluetoothConnectionStatus.Connected;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return null; }
        catch (Exception error)
        {
            ConfigurationStore.Log("读取标准蓝牙电池服务失败", error);
            return null;
        }
    }

    private static async Task<int?> ReadServiceAsync(GattDeviceService service, Func<bool> canRead,
        CancellationToken cancellation)
    {
        var result = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel,
            BluetoothCacheMode.Cached).AsTask(cancellation);
        if (result.Status != GattCommunicationStatus.Success)
            return null;

        foreach (var characteristic in result.Characteristics)
        {
            if (!canRead())
                return null;
            if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
                continue;
            var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cancellation);
            if (read.Status != GattCommunicationStatus.Success || read.Value?.Length != BatteryPayloadLength)
                continue;
            using var reader = DataReader.FromBuffer(read.Value);
            byte value = reader.ReadByte();
            return value <= MaximumPercent ? value : null;
        }
        return null;
    }
}
