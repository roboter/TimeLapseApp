using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using TimeLapseApp.Camera;
using TimeLapseApp.Storage;
using TimeLapseApp.UI;

namespace TimeLapseApp.Services;

/// <summary>
/// Foreground service that automatically captures photos at a fixed interval without user interaction.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeCamera)]
public sealed class TimeLapseForegroundService : Service
{
    public const string ActionStart = "com.companyname.TimeLapseApp.action.START";
    public const string ActionStop = "com.companyname.TimeLapseApp.action.STOP";
    public const string ExtraIntervalSeconds = "interval_seconds";
    public const string ExtraCameraId = "camera_id";
    public const string ExtraCameraLabel = "camera_label";

    private const string ChannelId = "TimeLapseCaptureChannel";
    private const int NotificationId = 1001;

    private readonly ICaptureStateStore _stateStore = AppServices.StateStore;
    private CancellationTokenSource? _cts;
    private Task? _captureLoopTask;
    private IPhotoStorage? _photoStorage;
    private PowerManager.WakeLock? _wakeLock;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionStop)
        {
            StopCapture();
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        var interval = Math.Clamp(intent?.GetIntExtra(ExtraIntervalSeconds, 5) ?? 5, 1, 600);
        var cameraId = intent?.GetStringExtra(ExtraCameraId);
        var cameraLabel = intent?.GetStringExtra(ExtraCameraLabel) ?? "Back Camera";

        var current = _stateStore.Current;
        if (current.IsRunning && current.IntervalSeconds == interval && current.CameraId == cameraId)
            return StartCommandResult.Sticky;

        if (current.IsRunning)
            StopCapture();

        StartInForeground(interval);
        StartCaptureLoop(interval, cameraId, cameraLabel);

        return StartCommandResult.Sticky;
    }

    private void StartInForeground(int intervalSeconds)
    {
        EnsureNotificationChannel();
        var status = _stateStore.Current;
        var notification = BuildNotification($"Auto-capturing every {FormatInterval(intervalSeconds)} ({status.PhotoCount} taken)");

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            StartForeground(NotificationId, notification, ForegroundService.TypeCamera);
        else
            StartForeground(NotificationId, notification);
    }

    private void StartCaptureLoop(int intervalSeconds, string? cameraId, string cameraLabel)
    {
        _photoStorage ??= AppServices.CreatePhotoStorage(this);
        _stateStore.MarkStarted(intervalSeconds, cameraId, cameraLabel, _photoStorage.GetAvailableBytes());
        AcquireWakeLock();

        var previousTask = _captureLoopTask;
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;

        _captureLoopTask = Task.Run(async () =>
        {
            try
            {
                if (previousTask is not null)
                {
                    try
                    {
                        await previousTask.ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore errors from the superseded loop.
                    }
                }

                token.ThrowIfCancellationRequested();

                using var cameraCapture = AppServices.CreateCameraCaptureService(this);
                await TakeAndRecordPhotoAsync(cameraCapture, cameraId, token).ConfigureAwait(false);

                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    await TakeAndRecordPhotoAsync(cameraCapture, cameraId, token).ConfigureAwait(false);
                }
            }
            catch (System.OperationCanceledException)
            {
                // Normal shutdown.
            }
            catch (Exception ex)
            {
                _stateStore.RecordCaptureError(ex.Message);
                _stateStore.MarkStopped();
                StopSelf();
            }
            finally
            {
                cts.Dispose();
            }
        });
    }

    private async Task TakeAndRecordPhotoAsync(ICameraCaptureService cameraCapture, string? cameraId, CancellationToken token)
    {
        if (_photoStorage is null)
            return;

        try
        {
            var photo = await cameraCapture.CapturePhotoAsync(cameraId, token).ConfigureAwait(false);
            var availableBytes = _photoStorage.GetAvailableBytes();
            _stateStore.RecordCaptureSuccess(photo, availableBytes);
            var count = _stateStore.Current.PhotoCount;
            UpdateNotification($"Captured {count} photo(s) • Latest: {System.IO.Path.GetFileName(photo.DisplayPath)}");
        }
        catch (System.OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _stateStore.RecordCaptureError(ex.Message);
            UpdateNotification($"Retrying after error: {ex.Message}");
        }
    }

    private void StopCapture()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _cts = null;
        ReleaseWakeLock();
        _stateStore.MarkStopped();
    }

    public override void OnDestroy()
    {
        StopCapture();
        base.OnDestroy();
    }

    private void AcquireWakeLock()
    {
        if (_wakeLock is not null)
            return;

        var pm = (PowerManager?)GetSystemService(PowerService);
        _wakeLock = pm?.NewWakeLock(WakeLockFlags.Partial, "TimeLapseApp::CaptureWakeLock");
        _wakeLock?.Acquire();
    }

    private void ReleaseWakeLock()
    {
        if (_wakeLock is { IsHeld: true })
            _wakeLock.Release();

        _wakeLock?.Dispose();
        _wakeLock = null;
    }

    private void EnsureNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager?.GetNotificationChannel(ChannelId) is not null)
            return;

        var channel = new NotificationChannel(ChannelId, "TimeLapse Auto Capture", NotificationImportance.Low)
        {
            Description = "Keeps automatic camera capture running."
        };
        manager?.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification(string contentText)
    {
        var pendingFlags = PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;

        var stopIntent = new Intent(this, typeof(TimeLapseForegroundService));
        stopIntent.SetAction(ActionStop);
        var stopPendingIntent = PendingIntent.GetService(this, 0, stopIntent, pendingFlags);

        var openIntent = new Intent(this, typeof(MainActivity));
        var openPendingIntent = PendingIntent.GetActivity(this, 0, openIntent, pendingFlags);

        Notification.Builder builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        builder.SetContentTitle("TimeLapse Auto Capture")
            .SetContentText(contentText)
            .SetSmallIcon(Android.Resource.Drawable.IcMenuCamera)
            .SetOngoing(true)
            .SetContentIntent(openPendingIntent)
            .AddAction(new Notification.Action.Builder(null, "Stop", stopPendingIntent).Build());

        return builder.Build()!;
    }

    private void UpdateNotification(string contentText)
    {
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.Notify(NotificationId, BuildNotification(contentText));
    }

    private static string FormatInterval(int seconds) =>
        seconds >= 60
            ? $"{seconds / 60}m {seconds % 60}s"
            : $"{seconds}s";
}
