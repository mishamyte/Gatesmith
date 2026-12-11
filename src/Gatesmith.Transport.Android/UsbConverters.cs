namespace Gatesmith.Transport.Android;

using Gatesmith.Device;
using Gatesmith.Usb.Ftdi;
using global::Android.App;
using global::Android.Content;
using global::Android.Hardware.Usb;

/// <summary>
/// FTDI converters on Android's USB host (On-The-Go). Only FTDI chips (vendor 0x0403) are listed: frames sent to
/// another device can confuse it. Opening one asks the user's permission first, unless Android already has it (the
/// app was opened from the "converter plugged in" prompt, which gives it that converter until it is unplugged).
/// </summary>
public sealed class UsbConverters(Context context)
{
    /// <summary>FTDI's USB vendor ID.</summary>
    public const int FtdiVendor = 0x0403;

    /// <summary>How long Android's permission dialog may stay unanswered before the connection gives up.</summary>
    private static readonly TimeSpan PermissionWait = TimeSpan.FromMinutes(2);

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
            var device = Find(name) ?? throw new DeviceException(ErrorCode.LinkLost, $"{name} is not plugged in");
            if (!Usb.HasPermission(device))
            {
                await AskAsync(device, name, ct);
            }

            // Opening sets the chip up, which blocks for a moment.
            return await Task.Run(() => Open(device, name), CancellationToken.None);
        }
        catch (Exception e) when (e is DeviceException { Code: not ErrorCode.LinkLost } or Java.Lang.Exception)
        {
            // Unplugged while asked or set up: refusals and failed requests then say only that it went away.
            if (!IsPluggedIn(name))
            {
                throw new DeviceException(ErrorCode.LinkLost, $"{name} was unplugged", e);
            }

            if (e is DeviceException)
            {
                throw;
            }

            throw new DeviceException(ErrorCode.PortError, $"cannot open {name}: {e.Message}", e);
        }
    }

    /// <summary>"USB 001/004" for /dev/bus/usb/001/004: the path's last two parts, or the whole name.</summary>
    private static string NameOf(UsbDevice d) =>
        (d.DeviceName ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var bus, var number]
            ? $"USB {bus}/{number}"
            : "USB " + d.DeviceName;

    /// <summary>Opens, claims and sets up the converter; the connection does not stay open behind an error.</summary>
    private ILink Open(UsbDevice device, string name)
    {
        var connection = Usb.OpenDevice(device)
            ?? throw new DeviceException(ErrorCode.PortError, $"{name}: Android would not open it");
        AndroidUsbConnection usb;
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

            usb = new AndroidUsbConnection(name, connection, usbInterface, input, output);
        }
        catch
        {
            connection.Close();
            throw;
        }

        // The link owns the connection from here, and closes it when it fails.
        return FtdiLink.Open(usb);
    }

    private IEnumerable<UsbDevice> Ftdi() =>
        (Usb.DeviceList?.Values ?? []).Where(d => d.VendorId == FtdiVendor);

    private UsbDevice? Find(string name) => Ftdi().FirstOrDefault(d => NameOf(d) == name);

    /// <summary>Whether the converter is still listed; true when Android cannot say, so the error stands.</summary>
    private bool IsPluggedIn(string name)
    {
        try
        {
            return Find(name) is not null;
        }
        catch (Java.Lang.Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Shows Android's permission dialog for <paramref name="device"/> and waits for the answer. Access granted another
    /// way (the "converter plugged in" prompt) counts as soon as Android has it, as the dialog may then stay unanswered
    /// behind the app.
    /// </summary>
    /// <exception cref="DeviceException">
    /// PortDenied: the user refused, or gave no answer in <see cref="PermissionWait"/>.
    /// </exception>
    private async Task AskAsync(UsbDevice device, string name, CancellationToken ct)
    {
        // One action per device: an answer about another converter (a dialog left open) is not this one's.
        var action = $"{context.PackageName}.USB_PERMISSION.{device.DeviceId}";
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
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (!answer.Task.IsCompleted)
            {
                if (Usb.HasPermission(device))
                {
                    return;
                }

                if (waited.Elapsed > PermissionWait)
                {
                    throw new DeviceException(ErrorCode.PortDenied, $"{name}: no answer to the USB permission request");
                }

                await Task.WhenAny(answer.Task, Task.Delay(500, ct)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }

            if (!await answer.Task.ConfigureAwait(false))
            {
                throw new DeviceException(ErrorCode.PortDenied, $"{name}: USB access denied");
            }
        }
        finally
        {
            context.UnregisterReceiver(receiver);
        }
    }
}
