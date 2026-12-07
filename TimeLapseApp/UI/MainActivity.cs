using Android;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using TimeLapseApp.Services;

namespace TimeLapseApp.UI;

[Activity(Label = "@string/app_name", MainLauncher = true)]
public class MainActivity : Activity
{
    private const int RequestPermissionsCode = 100;

    private readonly ICaptureStateStore _stateStore = AppServices.StateStore;
    private ImageView? _previewImage;
    private TextView? _statusText;
    private TextView? _countText;
    private TextView? _storageText;
    private TextView? _lastFileText;
    private TextView? _intervalLabel;
    private SeekBar? _intervalSeekBar;
    private Spinner? _cameraSpinner;
    private Button? _startButton;
    private Button? _stopButton;

    private int _selectedIntervalSeconds = 5;
    private bool _selectedFrontCamera;
    private bool _suppressSpinnerEvents = true;
    private string _loadedPreviewPath = string.Empty;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        _previewImage = FindViewById<ImageView>(Resource.Id.previewImage);
        _statusText = FindViewById<TextView>(Resource.Id.statusText);
        _countText = FindViewById<TextView>(Resource.Id.countText);
        _storageText = FindViewById<TextView>(Resource.Id.storageText);
        _lastFileText = FindViewById<TextView>(Resource.Id.lastFileText);
        _intervalLabel = FindViewById<TextView>(Resource.Id.intervalLabel);
        _intervalSeekBar = FindViewById<SeekBar>(Resource.Id.intervalSeekBar);
        _cameraSpinner = FindViewById<Spinner>(Resource.Id.cameraSpinner);
        _startButton = FindViewById<Button>(Resource.Id.startButton);
        _stopButton = FindViewById<Button>(Resource.Id.stopButton);

        SetupControls();

        _stateStore.RefreshStorageEstimate(AppServices.CreatePhotoStorage(this).GetAvailableBytes());
        _stateStore.Changed += OnStatusChanged;

        EnsurePermissionsAndStart();
        RefreshUi(_stateStore.Current);
    }

    protected override void OnDestroy()
    {
        _stateStore.Changed -= OnStatusChanged;
        base.OnDestroy();
    }

    private void SetupControls()
    {
        var current = _stateStore.Current;
        _selectedIntervalSeconds = current.IntervalSeconds;
        _selectedFrontCamera = current.UseFrontCamera;

        if (_intervalSeekBar is not null)
        {
            _intervalSeekBar.Progress = Math.Clamp(_selectedIntervalSeconds - 1, 0, 599);
            _intervalSeekBar.ProgressChanged += (_, args) =>
            {
                if (!args.FromUser)
                    return;

                _selectedIntervalSeconds = args.Progress + 1;
                UpdateIntervalLabel();
            };
            _intervalSeekBar.StopTrackingTouch += (_, _) =>
            {
                if (_stateStore.Current.IsRunning)
                    StartCaptureService();
            };
        }

        UpdateIntervalLabel();

        if (_cameraSpinner is not null)
        {
            var adapter = new ArrayAdapter<string>(
                this,
                Android.Resource.Layout.SimpleSpinnerItem,
                new[] { "Back Camera", "Front Camera" });
            adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
            _cameraSpinner.Adapter = adapter;
            _cameraSpinner.SetSelection(_selectedFrontCamera ? 1 : 0);
            _cameraSpinner.ItemSelected += (_, args) =>
            {
                if (_suppressSpinnerEvents)
                    return;

                var useFront = args.Position == 1;
                if (useFront == _selectedFrontCamera)
                    return;

                _selectedFrontCamera = useFront;
                if (_stateStore.Current.IsRunning)
                    StartCaptureService();
            };
            _cameraSpinner.Post(() => _suppressSpinnerEvents = false);
        }

        if (_startButton is not null)
            _startButton.Click += (_, _) => EnsurePermissionsAndStart();

        if (_stopButton is not null)
            _stopButton.Click += (_, _) => StopCaptureService();
    }

    private void EnsurePermissionsAndStart()
    {
        var missing = new List<string>();

        if (CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
            missing.Add(Manifest.Permission.Camera);

        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            missing.Add(Manifest.Permission.PostNotifications);
        }

        if (missing.Count > 0)
        {
            RequestPermissions(missing.ToArray(), RequestPermissionsCode);
            return;
        }

        StartCaptureService();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        if (requestCode != RequestPermissionsCode)
            return;

        if (CheckSelfPermission(Manifest.Permission.Camera) == Permission.Granted)
        {
            StartCaptureService();
        }
        else if (_statusText is not null)
        {
            _statusText.Text = "Camera permission is required for automatic capture.";
        }
    }

    private void StartCaptureService()
    {
        var intent = new Intent(this, typeof(TimeLapseForegroundService));
        intent.SetAction(TimeLapseForegroundService.ActionStart);
        intent.PutExtra(TimeLapseForegroundService.ExtraIntervalSeconds, _selectedIntervalSeconds);
        intent.PutExtra(TimeLapseForegroundService.ExtraUseFrontCamera, _selectedFrontCamera);

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            StartForegroundService(intent);
        else
            StartService(intent);
    }

    private void StopCaptureService()
    {
        var intent = new Intent(this, typeof(TimeLapseForegroundService));
        intent.SetAction(TimeLapseForegroundService.ActionStop);
        StartService(intent);
    }

    private void OnStatusChanged(CaptureStatus status) => RunOnUiThread(() => RefreshUi(status));

    private void RefreshUi(CaptureStatus status)
    {
        if (_statusText is not null)
        {
            var lensName = status.UseFrontCamera ? "Front" : "Back";
            if (!string.IsNullOrEmpty(status.LastError))
                _statusText.Text = $"Error: {status.LastError}";
            else if (status.IsRunning)
                _statusText.Text = $"Auto-capturing ({lensName}) every {FormatInterval(status.IntervalSeconds)}";
            else
                _statusText.Text = "Capture stopped";
        }

        if (_countText is not null)
        {
            var remaining = status.EstimatedRemainingPhotos;
            _countText.Text = remaining > 0
                ? $"Captured: {status.PhotoCount} • Est. remaining: ~{remaining:N0} photos"
                : $"Captured: {status.PhotoCount}";
        }

        if (_storageText is not null && status.AvailableStorageBytes > 0)
        {
            var avgBytes = status.AveragePhotoBytes > 0
                ? status.AveragePhotoBytes
                : CaptureStatus.DefaultEstimatedPhotoBytes;
            var avgLabel = status.AveragePhotoBytes > 0 ? "avg" : "est";
            _storageText.Text = $"Free: {FormatBytes(status.AvailableStorageBytes)} (~{FormatBytes(avgBytes)}/photo {avgLabel})";
        }

        if (_lastFileText is not null)
            _lastFileText.Text = string.IsNullOrEmpty(status.LastSavedPath)
                ? "Waiting for first photo..."
                : $"Last saved: {status.LastSavedPath}";

        if (_startButton is not null)
            _startButton.Enabled = !status.IsRunning;

        if (_stopButton is not null)
            _stopButton.Enabled = status.IsRunning;

        LoadPreviewIfNeeded(status);
    }

    private void LoadPreviewIfNeeded(CaptureStatus status)
    {
        if (_previewImage is null || string.IsNullOrEmpty(status.LastSavedPath))
            return;

        if (_loadedPreviewPath == status.LastSavedPath)
            return;

        _loadedPreviewPath = status.LastSavedPath;
        var filePath = status.LastFilePath;
        var contentUri = status.LastContentUri;

        Task.Run(() =>
        {
            var bitmap = DecodeThumbnail(filePath, contentUri);
            if (bitmap is null)
                return;

            RunOnUiThread(() =>
            {
                if (!IsDestroyed && !IsFinishing)
                    _previewImage?.SetImageBitmap(bitmap);
            });
        });
    }

    private Bitmap? DecodeThumbnail(string? filePath, Android.Net.Uri? contentUri)
    {
        try
        {
            var options = new BitmapFactory.Options { InSampleSize = 4 };
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                return BitmapFactory.DecodeFile(filePath, options);

            if (contentUri is not null && ContentResolver is not null)
            {
                using var stream = ContentResolver.OpenInputStream(contentUri);
                if (stream is not null)
                    return BitmapFactory.DecodeStream(stream, null, options);
            }
        }
        catch
        {
            // Ignore thumbnail decode failures so capture is unaffected.
        }

        return null;
    }

    private void UpdateIntervalLabel()
    {
        if (_intervalLabel is not null)
            _intervalLabel.Text = $"Interval: {FormatInterval(_selectedIntervalSeconds)}";
    }

    private static string FormatInterval(int seconds) =>
        seconds >= 60
            ? $"{seconds / 60}m {seconds % 60}s"
            : $"{seconds}s";

    private static string FormatBytes(long bytes)
    {
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (bytes >= gb) return $"{bytes / gb:F2} GB";
        if (bytes >= mb) return $"{bytes / mb:F1} MB";
        if (bytes >= kb) return $"{bytes / kb:F0} KB";
        return $"{bytes} B";
    }
}
