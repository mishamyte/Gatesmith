namespace Gatesmith.Transport.Android;

using global::Android.Content;
using global::Android.Hardware.Usb;

/// <summary>Hears the user's answer to a USB permission request.</summary>
internal sealed class PermissionReceiver(TaskCompletionSource<bool> answer) : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) =>
        answer.TrySetResult(intent?.GetBooleanExtra(UsbManager.ExtraPermissionGranted, false) ?? false);
}
