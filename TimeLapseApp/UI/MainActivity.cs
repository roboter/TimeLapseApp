using Android;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using TimeLapseApp.Camera;
using TimeLapseApp.Services;

namespace TimeLapseApp.UI;

[Activity(Label = "@string/app_name", MainLauncher = true, Theme = "@android:style/Theme.Material.NoActionBar")]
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
    private ImageButton? _captureToggleButton;

    private int _selectedIntervalSeconds = 5;
    private IReadOnlyList<CameraOption> _cameraOptions = [];
    private string? _selectedCameraId;
    private string _selectedCameraLabel = "Back Camera";
    private bool _suppressSpinnerEvents = true;
    private string _loadedPreviewPath = string.Empty;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        Window?.SetStatusBarColor(Color.ParseColor("#0D1117"));
        Window?.SetNavigationBarColor(Color.ParseColor("#0D1117"));

        _previewImage = FindViewById<ImageView>(Resource.Id.previewImage);
        _statusText = FindViewById<TextView>(Resource.Id.statusText);
        _countText = FindViewById<TextView>(Resource.Id.countText);
        _storageText = FindViewById<TextView>(Resource.Id.storageText);
        _lastFileText = FindViewById<TextView>(Resource.Id.lastFileText);
        _intervalLabel = FindViewById<TextView>(Resource.Id.intervalLabel);
        _intervalSeekBar = FindViewById<SeekBar>(Resource.Id.intervalSeekBar);
        _cameraSpinner = FindViewById<Spinner>(Resource.Id.cameraSpinner);
        _captureToggleButton = FindViewById<ImageButton>(Resource.Id.captureToggleButton);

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
        _cameraOptions = CameraDiscovery.GetAvailableCameras(this);

        if (_cameraOptions.Count > 0)
        {
            var initialOption = _cameraOptions.FirstOrDefault(c => c.CameraId == current.CameraId)
                ?? _cameraOptions.FirstOrDefault(c => c.IsBackFacing)
                ?? _cameraOptions[0];
            _selectedCameraId = initialOption.CameraId;
            _selectedCameraLabel = initialOption.DisplayName;
        }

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
            var labels = _cameraOptions.Count > 0
                ? _cameraOptions.Select(c => c.DisplayName).ToArray()
                : new[] { "Default Camera" };

            var adapter = new ArrayAdapter<string>(
                this,
                Android.Resource.Layout.SimpleSpinnerItem,
                labels);
            adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
            _cameraSpinner.Adapter = adapter;

            var selectedIndex = 0;
            if (!string.IsNullOrEmpty(_selectedCameraId))
            {
                for (var i = 0; i < _cameraOptions.Count; i++)
                {
                    if (_cameraOptions[i].CameraId == _selectedCameraId)
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            _cameraSpinner.SetSelection(selectedIndex);
            _cameraSpinner.ItemSelected += (_, args) =>
            {
                if (_suppressSpinnerEvents || args.Position < 0 || args.Position >= _cameraOptions.Count)
                    return;

                var chosen = _cameraOptions[args.Position];
                if (chosen.CameraId == _selectedCameraId)
                    return;

                _selectedCameraId = chosen.CameraId;
                _selectedCameraLabel = chosen.DisplayName;
                if (_stateStore.Current.IsRunning)
                    StartCaptureService();
            };
            _cameraSpinner.Post(() => _suppressSpinnerEvents = false);
        }

        if (_captureToggleButton is not null)
        {
            _captureToggleButton.Click += (_, _) =>
            {
                if (_stateStore.Current.IsRunning)
                    StopCaptureService();
                else
                    EnsurePermissionsAndStart();
            };
        }
    }

    private void EnsurePermissionsAndStart()
    {
        var missing = new List<string>();

        if (CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
            missing.Add(Manifest.Permission.Camera);

        if (!OperatingSystem.IsAndroidVersionAtLeast(29) &&
            CheckSelfPermission(Manifest.Permission.WriteExternalStorage) != Permission.Granted)
        {
            missing.Add(Manifest.Permission.WriteExternalStorage);
        }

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
        intent.PutExtra(TimeLapseForegroundService.ExtraCameraId, _selectedCameraId);
        intent.PutExtra(TimeLapseForegroundService.ExtraCameraLabel, _selectedCameraLabel);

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
            if (!string.IsNullOrEmpty(status.LastError))
                _statusText.Text = $"Error: {status.LastError}";
            else if (status.IsRunning)
                _statusText.Text = $"Auto-capturing ({status.CameraLabel}) every {FormatInterval(status.IntervalSeconds)}";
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

        if (_captureToggleButton is not null)
        {
            _captureToggleButton.SetImageResource(
                status.IsRunning ? Resource.Drawable.ic_stop : Resource.Drawable.ic_play);
            _captureToggleButton.ContentDescription = status.IsRunning
                ? "Stop automatic capture"
                : "Start automatic capture";
        }

        LoadPreviewIfNeeded(status);
    }

    private void LoadPreviewIfNeeded(CaptureStatus status)
    {
        if (_previewImage is null || string.IsNullOrEmpty(status.LastSavedPath))
            return;

        if (_loadedPreviewPath == status.LastSavedPath)
            return;

        _loadedPreviewPath = status.LastSavedPath;
        var jpegBytes = status.LastJpegBytes;
        var filePath = status.LastFilePath;
        var contentUri = status.LastContentUri;

        Task.Run(() =>
        {
            var bitmap = DecodeThumbnail(jpegBytes, filePath, contentUri);
            if (bitmap is null)
                return;

            RunOnUiThread(() =>
            {
                if (!IsDestroyed && !IsFinishing)
                    _previewImage?.SetImageBitmap(bitmap);
            });
        });
    }

    private Bitmap? DecodeThumbnail(byte[]? jpegBytes, string? filePath, Android.Net.Uri? contentUri)
    {
        try
        {
            var options = new BitmapFactory.Options { InSampleSize = 8 };
            if (jpegBytes is { Length: > 0 })
                return BitmapFactory.DecodeByteArray(jpegBytes, 0, jpegBytes.Length, options);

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
