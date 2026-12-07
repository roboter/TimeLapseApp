using TimeLapseApp.Storage;

namespace TimeLapseApp.Camera;

/// <summary>
/// Abstraction for headless still-photo capture.
/// </summary>
public interface ICameraCaptureService : IDisposable
{
    Task<SavedPhotoInfo> CapturePhotoAsync(bool useFrontCamera = false, CancellationToken cancellationToken = default);
}
