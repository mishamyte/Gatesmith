namespace Gatesmith.Android;

using Avalonia.Android;
using Gatesmith.App;
using global::Android.App;
using global::Android.Content.PM;
using global::Android.Hardware.Usb;
using global::Android.OS;
using global::Android.Views;

/// <summary>
/// The one screen. A converter in <c>Resources/xml/device_filter.xml</c> plugged in offers to open it, and opening it
/// that way gives the app access to that converter; one task, so the prompt brings back the running app, as does the
/// notification of a firmware update (<see cref="ShowUpdate"/>), for which it keeps the screen on, also once Android
/// made it anew.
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

    /// <summary>
    /// Shows a running firmware update (<see cref="UpdateService"/>, which keeps the app running) and keeps the screen
    /// on for it, from any thread; null when it ended.
    /// </summary>
    public static void ShowUpdate(UpdateNotice? notice)
    {
        MainActivity? activity;
        bool starts;
        lock (Gate)
        {
            starts = notice is not null && !awake;
            awake = notice is not null;
            activity = shown;
        }

        UpdateService.Show(notice);
        activity?.RunOnUiThread(() =>
        {
            activity.ApplyAwake();
            if (starts)
            {
                activity.AskToNotify();
            }
        });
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

    /// <summary>
    /// From Android 13, asks as an update starts for leave to show notifications, without which the update's shows only
    /// in the list of running apps. The update goes on meanwhile; Android stops asking once the user said no twice.
    /// </summary>
    private void AskToNotify()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 0);
        }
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
