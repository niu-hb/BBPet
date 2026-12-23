using System.Runtime.InteropServices;

namespace BBPet;

// Battery levels that Windows stores as device properties.
internal sealed class WindowsBatteryProperties
{
    private const uint Success = 0;
    private const uint PresentDevices = 0x100;
    private const uint ByteProperty = 0x03;
    private const uint GuidProperty = 0x0D;
    private const int AddressLength = 12;
    private const byte MaximumPercent = 100;
    private static readonly PropertyKey BluetoothBattery = new(new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), 2);
    private static readonly PropertyKey BatteryLife = new(new Guid("49cd1f76-5626-4b17-a4e8-18b4aa1a2213"), 10);
    private static readonly PropertyKey ContainerId = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    private readonly Dictionary<Guid, int> containers = [];
    private readonly Dictionary<string, int> addresses = new(StringComparer.OrdinalIgnoreCase);

    public int? Read(string containerId, IEnumerable<string> deviceAddresses)
    {
        if (Guid.TryParse(containerId, out var container) && containers.TryGetValue(container, out int value))
            return value;
        foreach (string address in deviceAddresses)
            if (addresses.TryGetValue(address, out value))
                return value;
        return null;
    }

    public static WindowsBatteryProperties Capture(CancellationToken cancellation)
    {
        var result = new WindowsBatteryProperties();
        if (CM_Get_Device_ID_List_SizeW(out uint length, null, PresentDevices) != Success || length == 0)
            return result;
        var ids = new char[length];
        if (CM_Get_Device_ID_ListW(null, ids, length, PresentDevices) != Success)
            return result;

        var data = new byte[Marshal.SizeOf<Guid>()];
        foreach (string id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            cancellation.ThrowIfCancellationRequested();
            if (CM_Locate_DevNodeW(out uint node, id, 0) != Success)
                continue;
            if (!ReadPercentage(node, BluetoothBattery, data) && !ReadPercentage(node, BatteryLife, data))
                continue;

            int value = data[0];
            if (ReadProperty(node, ContainerId, GuidProperty, data.Length, data))
            {
                var container = new Guid(data);
                if (container != Guid.Empty)
                    result.containers.TryAdd(container, value);
            }
            if (id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) && ReadAddress(id) is string address)
                result.addresses.TryAdd(address, value);
        }
        return result;
    }

    private static string? ReadAddress(string id)
    {
        const string Marker = "DEV_";
        int start = id.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || id.Length < start + Marker.Length + AddressLength)
            return null;
        string address = id.Substring(start + Marker.Length, AddressLength);
        return address.All(Uri.IsHexDigit) ? address : null;
    }

    private static bool ReadPercentage(uint node, PropertyKey key, byte[] buffer) =>
        ReadProperty(node, key, ByteProperty, sizeof(byte), buffer) && buffer[0] <= MaximumPercent;

    private static bool ReadProperty(uint node, PropertyKey key, uint type, int length, byte[] buffer)
    {
        uint size = (uint)buffer.Length;
        return CM_Get_DevNode_PropertyW(node, in key, out uint actual, buffer, ref size, 0) == Success &&
            size == length && actual == type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_ListW(string? filter,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        [Out] byte[] data, ref uint length, uint flags);
}
