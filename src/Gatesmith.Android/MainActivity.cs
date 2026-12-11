namespace Gatesmith.Android;

using Avalonia.Android;
using global::Android.App;
using global::Android.Content.PM;
using global::Android.Hardware.Usb;

/// <summary>
/// The one screen. A converter in <c>Resources/xml/device_filter.xml</c> plugged in offers to open it, and opening it
/// that way gives the app access to that converter; one task, so the prompt brings back the running app.
/// </summary>
[Activity(
    Label = "Gatesmith",
    Theme = "@style/Gatesmith.Theme",
    Icon = "@mipmap/icon",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = MainActivity.Handled)]
[IntentFilter([UsbManager.ActionUsbDeviceAttached])]
[MetaData(UsbManager.ActionUsbDeviceAttached, Resource = "@xml/device_filter")]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>Changes the app follows itself (turning, resizing, theme), so Android does not restart it.</summary>
    private const ConfigChanges Handled = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Density;
}
