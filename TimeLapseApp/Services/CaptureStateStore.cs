using TimeLapseApp.Storage;

namespace TimeLapseApp.Services;

public sealed class CaptureStateStore : ICaptureStateStore
{
    private readonly object _gate = new();
    private CaptureStatus _current = CaptureStatus.Initial;
    private long _totalCapturedBytes;
    private int _sessionSizeSamples;

    public CaptureStatus Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event Action<CaptureStatus>? Changed;

    public void RefreshStorageEstimate(long availableBytes) =>
        Update(s => s with { AvailableStorageBytes = availableBytes });

    public void MarkStarted(int intervalSeconds, string? cameraId, string cameraLabel, long availableBytes) =>
        Update(s => s with
        {
            IsRunning = true,
            IntervalSeconds = intervalSeconds,
            CameraId = cameraId,
            CameraLabel = cameraLabel,
            AvailableStorageBytes = availableBytes,
            LastError = null
        });

    public void RecordCaptureSuccess(SavedPhotoInfo photo, long availableBytes) =>
        Update(s =>
        {
            _totalCapturedBytes += photo.SizeBytes;
            _sessionSizeSamples++;
            var avgBytes = _totalCapturedBytes / _sessionSizeSamples;

            return s with
            {
                PhotoCount = s.PhotoCount + 1,
                LastSavedPath = photo.DisplayPath,
                LastFilePath = photo.FilePath,
                LastContentUri = photo.ContentUri,
                LastJpegBytes = photo.JpegBytes,
                AveragePhotoBytes = avgBytes,
                AvailableStorageBytes = availableBytes,
                LastError = null
            };
        });

    public void RecordCaptureError(string errorMessage) =>
        Update(s => s with { LastError = errorMessage });

    public void MarkStopped() =>
        Update(s => s with { IsRunning = false });

    private void Update(Func<CaptureStatus, CaptureStatus> transform)
    {
        CaptureStatus snapshot;
        lock (_gate)
        {
            _current = transform(_current);
            snapshot = _current;
        }

        Changed?.Invoke(snapshot);
    }
}
