using AndroidUri = Android.Net.Uri;

namespace TimeLapseApp.Storage;

public sealed record SavedPhotoInfo(
    string DisplayPath,
    string? FilePath,
    AndroidUri? ContentUri,
    long SizeBytes,
    byte[] JpegBytes);

/// <summary>
/// Persists captured JPEG image bytes and queries available storage space.
/// </summary>
public interface IPhotoStorage
{
    SavedPhotoInfo SaveJpeg(byte[] jpegBytes);
    long GetAvailableBytes();
}
