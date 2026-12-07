using Android.Hardware.Camera2;
using Android.Media;

namespace TimeLapseApp.Camera;

internal sealed class CameraStateCallback(
    TaskCompletionSource<CameraDevice> openedTcs,
    Action onDisconnectedOrError) : CameraDevice.StateCallback
{
    public override void OnOpened(CameraDevice camera) => openedTcs.TrySetResult(camera);

    public override void OnDisconnected(CameraDevice camera)
    {
        camera.Close();
        openedTcs.TrySetException(new InvalidOperationException("Camera disconnected."));
        onDisconnectedOrError();
    }

    public override void OnError(CameraDevice camera, CameraError error)
    {
        camera.Close();
        openedTcs.TrySetException(new InvalidOperationException($"Camera error: {error}"));
        onDisconnectedOrError();
    }
}

internal sealed class SessionStateCallback(TaskCompletionSource<CameraCaptureSession> tcs)
    : CameraCaptureSession.StateCallback
{
    public override void OnConfigured(CameraCaptureSession session) => tcs.TrySetResult(session);

    public override void OnConfigureFailed(CameraCaptureSession session) =>
        tcs.TrySetException(new InvalidOperationException("Failed to configure camera capture session."));
}

internal sealed class StillCaptureCallback(TaskCompletionSource<bool> tcs)
    : CameraCaptureSession.CaptureCallback
{
    public override void OnCaptureCompleted(CameraCaptureSession session, CaptureRequest request, TotalCaptureResult result) =>
        tcs.TrySetResult(true);

    public override void OnCaptureFailed(CameraCaptureSession session, CaptureRequest request, CaptureFailure failure) =>
        tcs.TrySetException(new InvalidOperationException($"Capture failed: {failure.Reason}"));
}

internal sealed class ImageAvailableListener(Action<ImageReader> onAvailable)
    : Java.Lang.Object, ImageReader.IOnImageAvailableListener
{
    public void OnImageAvailable(ImageReader? reader)
    {
        if (reader is not null)
            onAvailable(reader);
    }
}
