using Android.Content;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using Java.Nio;
using TimeLapseApp.Storage;
using Size = Android.Util.Size;

namespace TimeLapseApp.Camera;

/// <summary>
/// Headless Camera2 capture service with automatic session recovery on disconnect or transient failure.
/// </summary>
public sealed class Camera2CaptureService : ICameraCaptureService
{
    private readonly Context _context;
    private readonly IPhotoStorage _storage;
    private readonly SemaphoreSlim _captureLock = new(1, 1);

    private HandlerThread? _backgroundThread;
    private Handler? _backgroundHandler;
    private CameraDevice? _cameraDevice;
    private CameraCaptureSession? _captureSession;
    private ImageReader? _imageReader;
    private SurfaceTexture? _dummySurfaceTexture;
    private Surface? _dummySurface;
    private int _sensorOrientation;
    private string? _activeCameraId;
    private bool _disposed;

    private TaskCompletionSource<SavedPhotoInfo>? _pendingSaveTcs;

    public Camera2CaptureService(Context context, IPhotoStorage storage)
    {
        _context = context.ApplicationContext ?? context;
        _storage = storage;
    }

    public async Task<SavedPhotoInfo> CapturePhotoAsync(string? cameraId = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _captureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureSessionAsync(cameraId, cancellationToken).ConfigureAwait(false);

            if (_cameraDevice is null || _captureSession is null || _imageReader?.Surface is null)
                throw new InvalidOperationException("Camera session is not initialized.");

            var saveTcs = new TaskCompletionSource<SavedPhotoInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingSaveTcs = saveTcs;
            using var reg = cancellationToken.Register(() => saveTcs.TrySetCanceled(cancellationToken));

            var stillBuilder = _cameraDevice.CreateCaptureRequest(CameraTemplate.StillCapture);
            stillBuilder.AddTarget(_imageReader.Surface);
            stillBuilder.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
            stillBuilder.Set(CaptureRequest.ControlAeMode!, (int)ControlAEMode.On);
            stillBuilder.Set(CaptureRequest.JpegOrientation!, _sensorOrientation);

            var captureDoneTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _captureSession.Capture(stillBuilder.Build(), new StillCaptureCallback(captureDoneTcs), _backgroundHandler);

            await captureDoneTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            return await saveTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not System.OperationCanceledException)
        {
            // Reset session so the next tick cleanly re-initializes the camera hardware.
            ResetSession();
            throw;
        }
        finally
        {
            _pendingSaveTcs = null;
            _captureLock.Release();
        }
    }

    private async Task EnsureSessionAsync(string? requestedCameraId, CancellationToken cancellationToken)
    {
        var manager = (CameraManager?)_context.GetSystemService(Context.CameraService)
            ?? throw new InvalidOperationException("CameraManager service is unavailable.");

        var resolvedId = SelectCameraId(manager, requestedCameraId);
        if (_cameraDevice is not null && _captureSession is not null && _activeCameraId == resolvedId)
            return;

        ResetSession();
        StartBackgroundThread();

        _activeCameraId = resolvedId;
        var characteristics = manager.GetCameraCharacteristics(resolvedId);
        _sensorOrientation = (int)(characteristics.Get(CameraCharacteristics.SensorOrientation) ?? 0);

        var jpegSize = SelectJpegSize(characteristics);
        _imageReader = ImageReader.NewInstance(jpegSize.Width, jpegSize.Height, ImageFormatType.Jpeg, maxImages: 2);
        _imageReader.SetOnImageAvailableListener(new ImageAvailableListener(OnImageAvailable), _backgroundHandler);

        _dummySurfaceTexture = new SurfaceTexture(0);
        _dummySurfaceTexture.SetDefaultBufferSize(640, 480);
        _dummySurface = new Surface(_dummySurfaceTexture);

        _cameraDevice = await OpenCameraAsync(manager, resolvedId, cancellationToken).ConfigureAwait(false);
        _captureSession = await CreateSessionAsync(_cameraDevice, _dummySurface, _imageReader.Surface!, cancellationToken).ConfigureAwait(false);

        var previewRequest = _cameraDevice.CreateCaptureRequest(CameraTemplate.Preview);
        previewRequest.AddTarget(_dummySurface);
        previewRequest.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
        previewRequest.Set(CaptureRequest.ControlAeMode!, (int)ControlAEMode.On);
        _captureSession.SetRepeatingRequest(previewRequest.Build(), null, _backgroundHandler);

        // Allow 3A (auto-exposure / auto-focus / auto-white-balance) to settle.
        await Task.Delay(600, cancellationToken).ConfigureAwait(false);
    }

    private void OnImageAvailable(ImageReader reader)
    {
        Image? image = null;
        try
        {
            image = reader.AcquireLatestImage();
            if (image is null)
                return;

            ByteBuffer buffer = image.GetPlanes()![0].Buffer!;
            var bytes = new byte[buffer.Remaining()];
            buffer.Get(bytes);

            var savedLocation = _storage.SaveJpeg(bytes);
            _pendingSaveTcs?.TrySetResult(savedLocation);
        }
        catch (Exception ex)
        {
            _pendingSaveTcs?.TrySetException(ex);
        }
        finally
        {
            image?.Close();
        }
    }

    private static string SelectCameraId(CameraManager manager, string? requestedCameraId)
    {
        var ids = manager.GetCameraIdList();
        if (ids.Length == 0)
            throw new InvalidOperationException("No cameras found on this device.");

        if (!string.IsNullOrEmpty(requestedCameraId) && ids.Contains(requestedCameraId))
            return requestedCameraId;

        foreach (var id in ids)
        {
            var characteristics = manager.GetCameraCharacteristics(id);
            var facing = characteristics.Get(CameraCharacteristics.LensFacing);
            if (facing is Java.Lang.Integer facingInt && facingInt.IntValue() == (int)LensFacing.Back)
                return id;
        }

        return ids[0];
    }

    private static Size SelectJpegSize(CameraCharacteristics characteristics)
    {
        var map = (StreamConfigurationMap?)characteristics.Get(CameraCharacteristics.ScalerStreamConfigurationMap);
        var sizes = map?.GetOutputSizes((int)ImageFormatType.Jpeg);
        if (sizes is null || sizes.Length == 0)
            return new Size(1280, 720);

        var preferred = sizes
            .Where(s => s.Width <= 1920 && s.Height <= 1080)
            .OrderByDescending(s => s.Width * s.Height)
            .FirstOrDefault();

        return preferred ?? sizes.OrderByDescending(s => s.Width * s.Height).First();
    }

    private Task<CameraDevice> OpenCameraAsync(CameraManager manager, string cameraId, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<CameraDevice>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        manager.OpenCamera(cameraId, new CameraStateCallback(tcs, ResetSession), _backgroundHandler);
        return tcs.Task;
    }

    private Task<CameraCaptureSession> CreateSessionAsync(
        CameraDevice device,
        Surface previewSurface,
        Surface captureSurface,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<CameraCaptureSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

        var outputs = new List<Surface> { previewSurface, captureSurface };
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            var configs = outputs.Select(s => new OutputConfiguration(s)).ToList();
            var sessionConfig = new SessionConfiguration(
                (int)SessionType.Regular,
                configs,
                Java.Util.Concurrent.Executors.NewSingleThreadExecutor()!,
                new SessionStateCallback(tcs));
            device.CreateCaptureSession(sessionConfig);
        }
        else
        {
#pragma warning disable CA1422 // Required for Android API 24-27
            device.CreateCaptureSession(outputs, new SessionStateCallback(tcs), _backgroundHandler);
#pragma warning restore CA1422
        }

        return tcs.Task;
    }

    private void StartBackgroundThread()
    {
        if (_backgroundThread is not null)
            return;

        _backgroundThread = new HandlerThread("CameraBackground");
        _backgroundThread.Start();
        _backgroundHandler = new Handler(_backgroundThread.Looper!);
    }

    private void StopBackgroundThread()
    {
        if (_backgroundThread is null)
            return;

        _backgroundThread.QuitSafely();
        try
        {
            _backgroundThread.Join(1000);
        }
        catch (Java.Lang.InterruptedException)
        {
        }
        finally
        {
            _backgroundThread = null;
            _backgroundHandler = null;
        }
    }

    private void ResetSession()
    {
        _captureSession?.Close();
        _captureSession?.Dispose();
        _captureSession = null;

        _cameraDevice?.Close();
        _cameraDevice?.Dispose();
        _cameraDevice = null;

        _imageReader?.Close();
        _imageReader?.Dispose();
        _imageReader = null;

        _dummySurface?.Release();
        _dummySurface?.Dispose();
        _dummySurface = null;

        _dummySurfaceTexture?.Release();
        _dummySurfaceTexture?.Dispose();
        _dummySurfaceTexture = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ResetSession();
        StopBackgroundThread();
        _captureLock.Dispose();
    }
}
