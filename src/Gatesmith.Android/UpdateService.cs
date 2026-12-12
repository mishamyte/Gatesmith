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
/// lock. It starts as an update starts, from a tap, while the app is on screen, so Android allows it. When it cannot
/// start, nothing keeps the update going. When Android refuses the foreground anyway, the service stops too: in the
/// background only, Android would stop it soon after the app left the screen, and the update with it. When Android
/// gives no wake lock, the service stays, but the phone may sleep. In each case app.log and logcat record why, and the
/// app is told to stay on screen.
/// Used on the UI thread (Android's main thread), as the service's own calls are.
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

    /// <summary>Whom to tell that the running update cannot go on off screen; null while none runs.</summary>
    private static Action? refused;

    /// <summary>The service, once Android started it in the foreground.</summary>
    private static UpdateService? running;

    /// <summary>Whether a failed progress of the running update was logged: the next ones are not.</summary>
    private static bool progressWarned;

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

    /// <summary>
    /// Starts the service as an update starts, shows how far it is, and stops it as it ends (null): the service's part
    /// of <see cref="MainActivity.ShowUpdate"/>, and throws nothing. It calls <paramref name="unguarded"/> when the
    /// start fails; <see cref="OnStartCommand"/> calls it when Android refuses the foreground or gives no wake lock.
    /// </summary>
    /// <returns>Whether an update started or ended.</returns>
    public static bool Show(UpdateNotice? notice, Action unguarded)
    {
        UpdateNotice? before;
        UpdateService? service;
        lock (Gate)
        {
            (before, asked, service, refused) = (asked, notice, running, notice is null ? null : unguarded);
        }

        var starting = before is null && notice is not null;
        try
        {
            var context = Application.Context;
            switch (before, notice)
            {
                case (null, not null):
                    progressWarned = false;

                    // Null when Android found no such service: nothing keeps the update going then.
                    _ = context.StartService(new Intent(context, typeof(UpdateService)))
                        ?? throw new InvalidOperationException("Android did not find the update service");
                    break;
                case (not null, null):
                    context.StopService(new Intent(context, typeof(UpdateService)));
                    break;
                case (_, { } now):
                    service?.Notify(now);
                    break;
            }
        }
        catch (Exception e)
        {
            // Called as the update starts, goes and ends: nothing may throw into it. A failed start leaves the update
            // unguarded; a failed progress leaves the notification as it was, said once an update so as not to crowd
            // app.log out; a failed end has the service stop itself.
            var progress = !starting && notice is not null;
            if (!progress || !progressWarned)
            {
                Warn("The update service could not start, stop or show the update", e);
            }

            progressWarned |= progress;
            if (starting)
            {
                unguarded();
            }
            else if (notice is null)
            {
                service?.StopItself();
            }
        }

        return starting || (before is not null && notice is null);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        UpdateNotice? notice;
        Action? unguarded;
        lock (Gate)
        {
            (notice, unguarded) = (asked, refused);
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
        catch (Exception e)
        {
            // Android's refusal, or the notification could not be built: either way nothing keeps the update going.
            Warn("The update could not run in the foreground", e);
            unguarded?.Invoke();
            StopItself();
            return StartCommandResult.NotSticky;
        }

        lock (Gate)
        {
            running = this;
        }

        try
        {
            if (wake is null)
            {
                wake = (GetSystemService(PowerService) as PowerManager)
                    ?.NewWakeLock(WakeLockFlags.Partial, "Gatesmith:update")
                    ?? throw new InvalidOperationException("Android gave no wake lock");
                wake.SetReferenceCounted(false);
            }

            // Not reference counted: acquired again, a lock from an earlier update, still held or run out, gets the
            // whole WakeLimit anew.
            wake.Acquire((long)WakeLimit.TotalMilliseconds);
        }
        catch (Exception e)
        {
            // The phone may sleep off screen, and the update stall with it.
            Warn("The update could not keep the phone awake", e);
            unguarded?.Invoke();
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

    /// <summary>
    /// Records in logcat and app.log what failed around an update on Android; called before what is done about it. It
    /// throws nothing, and one that fails does not keep the other from recording it.
    /// </summary>
    internal static void Warn(string what, Exception e)
    {
        string text;
        try
        {
            text = $"{what}: {e}";
        }
        catch (Exception)
        {
            text = $"{what}: {e.GetType().FullName}";
        }

        try
        {
            global::Android.Util.Log.Warn("Gatesmith", text);
        }
        catch (Exception)
        {
            // app.log may still take it.
        }

        try
        {
            Logger.TryGet(LogEventLevel.Warning, "Android")?.Log(null, "{Text}", text);
        }
        catch (Exception)
        {
            // Nowhere left to say it.
        }
    }

    /// <summary>
    /// Stops the service when stopping it from outside failed: its wake lock and notification go too.
    /// </summary>
    private void StopItself()
    {
        try
        {
            StopSelf();
        }
        catch (Exception e)
        {
            Warn("The update service could not stop", e);
        }
    }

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
