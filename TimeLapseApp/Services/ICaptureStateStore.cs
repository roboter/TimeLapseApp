using TimeLapseApp.Storage;

namespace TimeLapseApp.Services;

/// <summary>
/// Thread-safe observable store for timelapse capture status.
/// </summary>
public interface ICaptureStateStore
{
    CaptureStatus Current { get; }
    event Action<CaptureStatus>? Changed;

    void RefreshStorageEstimate(long availableBytes);
    void MarkStarted(int intervalSeconds, bool useFrontCamera, long availableBytes);
    void RecordCaptureSuccess(SavedPhotoInfo photo, long availableBytes);
    void RecordCaptureError(string errorMessage);
    void MarkStopped();
}
