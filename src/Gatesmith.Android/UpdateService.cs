namespace Gatesmith.Android;

using Avalonia.Logging;
using Gatesmith.App;
using global::Android.App;
using global::Android.Content;
using global::Android.Content.PM;
using global::Android.OS;

/// <summary>
/// Keeps the app running and the phone awake while a firmware update runs (<see cref="Show"/>), so neither Android
/// stopping an app in the background nor sleep stops the update halfway: a foreground service for the connected
/// converter, whose notification shows how far the update is (tapping it brings the app back), and a partial wake
/// lock. It starts as an update starts, from a tap, while the app is on screen, so Android allows it. When Android
/// refuses the foreground anyway, the update runs as it did without the service, and app.log records the refusal.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice)]
public sealed class UpdateService : Service
{
    private const int NoticeId = 1;
    private const string ChannelId = "update";

    /// <summary>The longest an update keeps the phone awake, should its end never come; one takes minutes.</summary>
    private static readonly TimeSpan WakeLimit = TimeSpan.FromMinutes(30);

    private static readonly Lock Gate = new();

    /// <summary>The update shown last; null while none runs.</summary>
    private static UpdateNotice? asked;

    /// <summary>The service, once Android started it.</summary>
    private static UpdateService? running;

    private PowerManager.WakeLock? wake;
    private string? channelName;

    /// <summary>The notification's parts that stay the same through an update.</summary>
    private Notification.Builder? notices;

    /// <summary>Gets a value indicating whether an update runs: shown, and not ended yet.</summary>
    public static bool Runs
    {
        get
        {
            lock (Gate)
            {
                return asked is not null;
            }
        }
    }

    /// <summary>Starts the service as an update starts, shows how far it is, and stops it as it ends (null).</summary>
    /// <returns>Whether an update started or ended.</returns>
    public static bool Show(UpdateNotice? notice)
    {
        UpdateNotice? before;
        UpdateService? service;
        lock (Gate)
        {
            (before, asked, service) = (asked, notice, running);
        }

        var context = Application.Context;
        try
        {
            switch (before, notice)
            {
                case (null, not null):
                    context.StartService(new Intent(context, typeof(UpdateService)));
                    break;
                case (not null, null):
                    context.StopService(new Intent(context, typeof(UpdateService)));
                    break;
                case (_, { } now):
                    service?.Notify(now);
                    break;
            }
        }
        catch (Java.Lang.Exception e)
        {
            Warn("The update service could not start or stop", e);
        }

        return (before is null) != (notice is null);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        UpdateNotice? notice;
        lock (Gate)
        {
            (notice, running) = (asked, this);
        }

        // The update ended before Android started the service.
        if (notice is null)
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                StartForeground(NoticeId, Build(notice), ForegroundService.TypeConnectedDevice);
            }
            else
            {
                StartForeground(NoticeId, Build(notice));
            }
        }
        catch (Java.Lang.Exception e)
        {
            Warn("Android did not let the update run in the foreground", e);
        }

        if (wake is null && GetSystemService(PowerService) is PowerManager power)
        {
            wake = power.NewWakeLock(WakeLockFlags.Partial, "Gatesmith:update");
            wake?.SetReferenceCounted(false);
            wake?.Acquire((long)WakeLimit.TotalMilliseconds);
        }

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        lock (Gate)
        {
            if (running == this)
            {
                running = null;
            }
        }

        if (wake is { IsHeld: true })
        {
            wake.Release();
        }

        wake = null;
        StopForeground(StopForegroundFlags.Remove);
        NotificationManager.FromContext(this)?.Cancel(NoticeId);
        base.OnDestroy();
    }

    /// <summary>Records in app.log what Android refused for an update, which goes on without it.</summary>
    internal static void Warn(string what, Java.Lang.Exception e) =>
        Logger.TryGet(LogEventLevel.Warning, "Android")?.Log(null, "{What}: {Error}", what, e.Message);

    private void Notify(UpdateNotice notice) => NotificationManager.FromContext(this)?.Notify(NoticeId, Build(notice));

    /// <summary>The notification for <paramref name="notice"/>, in a quiet channel named in the app's words.</summary>
    private Notification Build(UpdateNotice notice)
    {
        if (notice.Channel != channelName)
        {
            channelName = notice.Channel;
            NotificationManager.FromContext(this)?.CreateNotificationChannel(
                new NotificationChannel(ChannelId, notice.Channel, NotificationImportance.Low));
        }

        if (notices is null)
        {
            var app = new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask);
            notices = new Notification.Builder(this, ChannelId)
                .SetSmallIcon(Resource.Drawable.update_notice)
                .SetOngoing(true)
                .SetOnlyAlertOnce(true)
                .SetCategory(Notification.CategoryProgress)
                .SetContentIntent(PendingIntent.GetActivity(
                    this, 0, app, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                notices.SetForegroundServiceBehavior((int)NotificationForegroundService.Immediate);
            }
        }

        return notices
            .SetContentTitle(notice.Title)
            .SetContentText(notice.Text)
            .SetProgress(100, notice.Percent, false)
            .Build();
    }
}
