using AndroidUri = Android.Net.Uri;

namespace TimeLapseApp.Services;

/// <summary>
/// Immutable snapshot of the automatic timelapse capture state and storage estimates.
/// </summary>
public sealed record CaptureStatus(
    bool IsRunning,
    int PhotoCount,
    int IntervalSeconds,
    string? CameraId,
    string CameraLabel,
    string LastSavedPath,
    string? LastFilePath,
    AndroidUri? LastContentUri,
    byte[]? LastJpegBytes,
    long AveragePhotoBytes,
    long AvailableStorageBytes,
    string? LastError)
{
    public const long DefaultEstimatedPhotoBytes = 800_000;

    public long EstimatedRemainingPhotos
    {
        get
        {
            var avg = AveragePhotoBytes > 0 ? AveragePhotoBytes : DefaultEstimatedPhotoBytes;
            return AvailableStorageBytes > 0 ? AvailableStorageBytes / avg : 0;
        }
    }

    public static CaptureStatus Initial { get; } = new(
        IsRunning: false,
        PhotoCount: 0,
        IntervalSeconds: 5,
        CameraId: null,
        CameraLabel: "Back Camera",
        LastSavedPath: string.Empty,
        LastFilePath: null,
        LastContentUri: null,
        LastJpegBytes: null,
        AveragePhotoBytes: 0,
        AvailableStorageBytes: 0,
        LastError: null);
}
