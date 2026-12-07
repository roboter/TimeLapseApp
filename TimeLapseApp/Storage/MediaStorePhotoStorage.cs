using Android.Content;
using Android.OS;
using Android.Provider;

namespace TimeLapseApp.Storage;

/// <summary>
/// Saves captured JPEGs directly into Android MediaStore so photos appear immediately in the Gallery.
/// </summary>
public sealed class MediaStorePhotoStorage : IPhotoStorage
{
    private const string AlbumFolder = "Pictures/TimeLapseApp";
    private readonly Context _context;

    public MediaStorePhotoStorage(Context context)
    {
        _context = context.ApplicationContext ?? context;
    }

    public SavedPhotoInfo SaveJpeg(byte[] jpegBytes)
    {
        ArgumentNullException.ThrowIfNull(jpegBytes);
        var fileName = $"IMG_{DateTime.Now:yyyyMMdd_HHmmss_fff}.jpg";

        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.Title, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, "image/jpeg");
        values.Put(MediaStore.Images.IImageColumns.DateTaken, Java.Lang.JavaSystem.CurrentTimeMillis());

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            values.Put(MediaStore.IMediaColumns.RelativePath, AlbumFolder);
        }

        var resolver = _context.ContentResolver
            ?? throw new InvalidOperationException("ContentResolver is unavailable.");
        var uri = resolver.Insert(MediaStore.Images.Media.ExternalContentUri!, values)
            ?? throw new IOException("Failed to create MediaStore entry.");

        using var stream = resolver.OpenOutputStream(uri)
            ?? throw new IOException("Failed to open MediaStore output stream.");
        stream.Write(jpegBytes, 0, jpegBytes.Length);
        stream.Flush();

        return new SavedPhotoInfo($"Gallery/{fileName}", FilePath: null, uri, jpegBytes.LongLength, jpegBytes);
    }

    public long GetAvailableBytes()
    {
        try
        {
            var path = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath
                ?? _context.FilesDir!.AbsolutePath;
            var statFs = new StatFs(path);
            return statFs.AvailableBytes;
        }
        catch
        {
            return 0;
        }
    }
}
