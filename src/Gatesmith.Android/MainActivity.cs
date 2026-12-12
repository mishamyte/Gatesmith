namespace Gatesmith.Android;

using Avalonia.Android;
using global::Android.App;
using global::Android.Content.PM;
using global::Android.Hardware.Usb;
using global::Android.OS;
using global::Android.Views;

/// <summary>
/// The one screen. A converter in <c>Resources/xml/device_filter.xml</c> plugged in offers to open it, and opening it
/// that way gives the app access to that converter; one task, so the prompt brings back the running app. It keeps the
/// screen on while the app asks (<see cref="KeepAwake"/>: a firmware update), also once Android made it anew.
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

    private static readonly Lock Gate = new();
    private static MainActivity? shown;
    private static bool awake;

    /// <summary>Keeps the screen on while <paramref name="on"/>, from any thread.</summary>
    public static void KeepAwake(bool on)
    {
        MainActivity? activity;
        lock (Gate)
        {
            awake = on;
            activity = shown;
        }

        activity?.RunOnUiThread(activity.ApplyAwake);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        lock (Gate)
        {
            shown = this;
        }

        ApplyAwake();
    }

    protected override void OnDestroy()
    {
        lock (Gate)
        {
            if (shown == this)
            {
                shown = null;
            }
        }

        base.OnDestroy();
    }

    /// <summary>Sets the window's keep-screen-on flag as asked last; on the UI thread.</summary>
    private void ApplyAwake()
    {
        bool on;
        lock (Gate)
        {
            on = awake;
        }

        if (on)
        {
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        }
        else
        {
            Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
        }
    }
}
