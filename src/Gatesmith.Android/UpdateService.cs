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
/// start, nothing keeps the update going. When it cannot run in the foreground anyway (Android refuses, or its
/// notification cannot be built), the service stops itself: in the background only, Android would stop it soon after
/// the app left the screen, and the update with it. When Android gives no wake lock, the service stays, but the phone
/// may sleep; when Android ends the service, nothing keeps the update going either. In each case app.log and logcat
/// record why, and the app is told to stay on screen.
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

    /// <summary>
    /// The update shown last, and whom to tell that it cannot go on off screen; null while none runs.
    /// </summary>
    private static (UpdateNotice Notice, Action Unguarded)? asked;

    /// <summary>The service, once Android started it in the foreground.</summary>
    private static UpdateService? running;

    /// <summary>
    /// Whether a failed progress (or language change) of the running update was logged: the next ones are not. Only
    /// <see cref="Show"/> uses it, on the UI thread.
    /// </summary>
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
    /// start fails; <see cref="OnStartCommand"/> calls it when the service cannot run in the foreground (Android
    /// refused, or its notification could not be built) or gets no wake lock, and <see cref="OnDestroy"/> when Android
    /// ends the service while the update runs.
    /// </summary>
    /// <returns>Whether an update started or ended.</returns>
    public static bool Show(UpdateNotice? notice, Action unguarded)
    {
        UpdateNotice? before;
        UpdateService? service;
        lock (Gate)
        {
            (before, asked, service) = (asked?.Notice, notice is null ? null : (notice, unguarded), running);
        }

        // Called as the update starts, goes and ends: nothing may throw into it.
        switch (before, notice)
        {
            case (null, not null):
                progressWarned = false;

                // Without the service, nothing keeps the update going.
                if (!Quietly("The update service could not start", Start))
                {
                    TellUnguarded(unguarded);
                }

                return true;
            case (not null, null):
                if (!Quietly("The update service could not be stopped", () => Application.Context.StopService(Self())))
                {
                    service?.StopItself();
                }

                return true;
            case (_, { } now):
                try
                {
                    service?.Notify(now);
                }
                catch (Exception e)
                {
                    // The notification stays as it was. Said once an update, so as not to crowd app.log out.
                    if (!progressWarned)
                    {
                        progressWarned = true;
                        Warn("The update's notification could not be shown", e);
                    }
                }

                return false;
            default:
                return false;
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        (UpdateNotice Notice, Action Unguarded)? update;
        lock (Gate)
        {
            update = asked;
        }

        // The update ended before Android started the service.
        if (update is not { } now)
        {
            StopItself();
            return StartCommandResult.NotSticky;
        }

        // Android's refusal, or the notification could not be built: either way nothing keeps the update going.
        if (!Quietly("The update could not run in the foreground", () => GoForeground(now.Notice)))
        {
            StopItself();
            TellUnguarded(now.Unguarded);
            return StartCommandResult.NotSticky;
        }

        lock (Gate)
        {
            running = this;
        }

        // The phone may sleep off screen, and the update stall with it.
        if (!Quietly("The update could not keep the phone awake", KeepAwake))
        {
            TellUnguarded(now.Unguarded);
        }

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        (UpdateNotice Notice, Action Unguarded)? update;
        bool ran;
        lock (Gate)
        {
            (update, ran) = (asked, running == this);
            if (ran)
            {
                running = null;
            }
        }

        // The service may end while an update runs (it stopped itself, or Android ended it): nothing here may throw
        // into Android's call. Once it ran in the foreground, only Android ends it before the update does.
        if (ran && update is { } now)
        {
            Warn("Android ended the update service while the update runs");
            TellUnguarded(now.Unguarded);
        }

        Quietly("The update's wake lock could not be let go", () =>
        {
            if (wake is { IsHeld: true })
            {
                wake.Release();
            }
        });
        wake = null;
        Quietly("The update service could not leave the foreground", () => StopForeground(StopForegroundFlags.Remove));
        Quietly(
            "The update's notification could not be removed",
            () => NotificationManager.FromContext(this)?.Cancel(NoticeId));
        base.OnDestroy();
    }

    /// <summary>
    /// Runs <paramref name="action"/>; what it throws is logged with <paramref name="what"/>, which says what failed
    /// (<see cref="Warn"/>), and goes no further: around an update, nothing may throw into it or into Android's calls.
    /// </summary>
    /// <returns>Whether <paramref name="action"/> ran without throwing.</returns>
    internal static bool Quietly(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            Warn(what, e);
            return false;
        }
    }

    /// <summary>
    /// Records in logcat and app.log what failed around an update on Android, and the error when there is one (its
    /// type alone when its text cannot be made); called before what is done about it. It throws nothing, and one log
    /// that fails does not keep the other from recording it.
    /// </summary>
    internal static void Warn(string what, Exception? e = null)
    {
        string text;
        try
        {
            text = e is null ? what : $"{what}: {e}";
        }
        catch (Exception)
        {
            text = $"{what}: {e!.GetType().FullName}";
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
            Logger.TryGet(LogEventLevel.Warning, "Android")?.Log(null, "{Warning}", text);
        }
        catch (Exception)
        {
            // Logcat may have it already.
        }
    }

    /// <summary>An intent for this service.</summary>
    private static Intent Self() => new(Application.Context, typeof(UpdateService));

    /// <summary>Starts the service; Android answers null when it found no such service.</summary>
    private static void Start() =>
        _ = Application.Context.StartService(Self())
            ?? throw new InvalidOperationException("Android did not find the update service");

    /// <summary>Tells the app that the update cannot go on off screen, so that it says to stay on screen.</summary>
    private static void TellUnguarded(Action unguarded) =>
        Quietly("The app could not be told to stay on screen", unguarded);

    /// <summary>
    /// Stops the service from inside: when stopping it from outside failed, when the update ended before it started,
    /// or when it cannot run in the foreground. Its wake lock and notification go too (<see cref="OnDestroy"/>).
    /// </summary>
    private void StopItself() => Quietly("The update service could not stop", StopSelf);

    private void GoForeground(UpdateNotice notice)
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

    /// <summary>
    /// Holds a partial wake lock for <see cref="WakeLimit"/>. Not reference counted: acquired again, a lock from an
    /// earlier update, still held or run out, gets the whole limit anew.
    /// </summary>
    private void KeepAwake()
    {
        if (wake is null)
        {
            wake = (GetSystemService(PowerService) as PowerManager)
                ?.NewWakeLock(WakeLockFlags.Partial, "Gatesmith:update")
                ?? throw new InvalidOperationException("Android gave no wake lock");
            wake.SetReferenceCounted(false);
        }

        wake.Acquire((long)WakeLimit.TotalMilliseconds);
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
