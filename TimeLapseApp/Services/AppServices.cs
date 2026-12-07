using Android.Content;
using TimeLapseApp.Camera;
using TimeLapseApp.Storage;

namespace TimeLapseApp.Services;

/// <summary>
/// Lightweight composition root for app-wide services.
/// </summary>
public static class AppServices
{
    public static ICaptureStateStore StateStore { get; } = new CaptureStateStore();

    public static IPhotoStorage CreatePhotoStorage(Context context) =>
        new MediaStorePhotoStorage(context);

    public static ICameraCaptureService CreateCameraCaptureService(Context context)
    {
        var storage = CreatePhotoStorage(context);
        return new Camera2CaptureService(context, storage);
    }
}
