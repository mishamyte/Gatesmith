namespace Gatesmith.Transport.Android;

using Gatesmith.Device;
using Gatesmith.Usb.Ftdi;
using global::Android.App;
using global::Android.Content;
using global::Android.Hardware.Usb;

/// <summary>
/// FTDI converters on Android's USB host (On-The-Go). Only FTDI chips (vendor 0x0403) are listed: frames sent to
/// another device can confuse it. Opening one asks the user's permission first, unless Android already has it (the
/// app was opened from the "converter plugged in" prompt, with Always).
/// </summary>
public sealed class UsbConverters(Context context)
{
    /// <summary>FTDI's USB vendor ID.</summary>
    public const int FtdiVendor = 0x0403;

    /// <exception cref="DeviceException">PortError: the device has no USB host.</exception>
    private UsbManager Usb => context.GetSystemService(Context.UsbService) as UsbManager
        ?? throw new DeviceException(ErrorCode.PortError, "this device has no USB host");

    /// <summary>The FTDI converters plugged in now, by name.</summary>
    public IReadOnlyList<UsbConverter> List() =>
    [
        .. Ftdi().Select(d => new UsbConverter(NameOf(d), d.ProductId)).OrderBy(c => c.Name, StringComparer.Ordinal),
    ];

    /// <summary>Opens a link to the converter <paramref name="name"/>, asking the user's permission first.</summary>
    /// <exception cref="DeviceException">
    /// LinkLost when it is no longer plugged in, PortDenied when the user did not allow it, PortBusy when another app
    /// holds it, PortError when Android or the chip would not open it.
    /// </exception>
    public async Task<ILink> OpenAsync(string name, CancellationToken ct)
    {
        try
        {
            var device = Ftdi().FirstOrDefault(d => NameOf(d) == name)
                ?? throw new DeviceException(ErrorCode.LinkLost, $"{name} is not plugged in");
            if (!Usb.HasPermission(device) && !await AskAsync(device, ct))
            {
                throw new DeviceException(ErrorCode.PortDenied, $"{name}: the user did not allow USB access");
            }

            // Opening sets the chip up, which blocks for a moment.
            return await Task.Run(() => Open(device, name), CancellationToken.None);
        }
        catch (Java.Lang.Exception e)
        {
            throw new DeviceException(ErrorCode.PortError, $"cannot open {name}: {e.Message}", e);
        }
    }

    /// <summary>"USB 001/004" for /dev/bus/usb/001/004.</summary>
    private static string NameOf(UsbDevice d) =>
        "USB " + string.Join('/', (d.DeviceName ?? "?").Split('/', StringSplitOptions.RemoveEmptyEntries)[^2..]);

    /// <summary>Opens, claims and sets up the converter; the connection does not stay open behind an error.</summary>
    private ILink Open(UsbDevice device, string name)
    {
        var connection = Usb.OpenDevice(device)
            ?? throw new DeviceException(ErrorCode.PortError, $"{name}: Android would not open it");
        try
        {
            var usbInterface = device.InterfaceCount > 0
                ? device.GetInterface(0)
                : throw new DeviceException(ErrorCode.PortError, $"{name} has no interface");
            if (!connection.ClaimInterface(usbInterface, true))
            {
                throw new DeviceException(ErrorCode.PortBusy, $"{name} is in use by another app");
            }

            var endpoints = Enumerable.Range(0, usbInterface.EndpointCount)
                .Select(usbInterface.GetEndpoint)
                .OfType<UsbEndpoint>()
                .Where(e => e.Type == UsbAddressing.XferBulk)
                .ToList();
            var input = endpoints.FirstOrDefault(e => e.Direction == UsbAddressing.In);
            var output = endpoints.FirstOrDefault(e => e.Direction == UsbAddressing.Out);
            if (input is null || output is null)
            {
                connection.ReleaseInterface(usbInterface);
                throw new DeviceException(ErrorCode.PortError, $"{name} has no bulk endpoints");
            }

            return FtdiLink.Open(new AndroidUsbConnection(name, connection, usbInterface, input, output));
        }
        catch (Exception e) when (e is DeviceException or Java.Lang.Exception)
        {
            connection.Close();
            throw;
        }
    }

    private IEnumerable<UsbDevice> Ftdi() =>
        (Usb.DeviceList?.Values ?? []).Where(d => d.VendorId == FtdiVendor);

    /// <summary>Shows Android's permission dialog for <paramref name="device"/> and waits for the answer.</summary>
    private async Task<bool> AskAsync(UsbDevice device, CancellationToken ct)
    {
        var action = context.PackageName + ".USB_PERMISSION";
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = new PermissionReceiver(answer);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            context.RegisterReceiver(receiver, new IntentFilter(action), ReceiverFlags.NotExported);
        }
        else
        {
            context.RegisterReceiver(receiver, new IntentFilter(action));
        }

        try
        {
            // Mutable from Android 12 (mutable before): Android adds the device and the answer to the intent. Explicit
            // (this package only), as Android 14 asks of a mutable one.
            var intent = new Intent(action).SetPackage(context.PackageName);
            var flags = PendingIntentFlags.UpdateCurrent;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                flags |= PendingIntentFlags.Mutable;
            }

            var pending = PendingIntent.GetBroadcast(context, 0, intent, flags);
            Usb.RequestPermission(device, pending);
            using (ct.Register(() => answer.TrySetCanceled(ct)))
            {
                return await answer.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            context.UnregisterReceiver(receiver);
        }
    }
}
