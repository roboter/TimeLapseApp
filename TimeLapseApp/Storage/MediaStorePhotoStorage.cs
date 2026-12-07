using Android.Content;
using Android.OS;
using Android.Provider;
using Path = System.IO.Path;

namespace TimeLapseApp.Storage;

/// <summary>
/// Saves captured JPEGs to MediaStore (Android 10+) or app-specific Pictures directory (Android 7-9).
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

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
            values.Put(MediaStore.IMediaColumns.MimeType, "image/jpeg");
            values.Put(MediaStore.IMediaColumns.RelativePath, AlbumFolder);

            var resolver = _context.ContentResolver
                ?? throw new InvalidOperationException("ContentResolver is unavailable.");
            var uri = resolver.Insert(MediaStore.Images.Media.ExternalContentUri!, values)
                ?? throw new IOException("Failed to create MediaStore entry.");

            using var stream = resolver.OpenOutputStream(uri)
                ?? throw new IOException("Failed to open MediaStore output stream.");
            stream.Write(jpegBytes, 0, jpegBytes.Length);
            stream.Flush();
            return new SavedPhotoInfo($"{AlbumFolder}/{fileName}", FilePath: null, uri, jpegBytes.LongLength);
        }

        var dir = GetAppPicturesDirectory();
        Directory.CreateDirectory(dir);
        var filePath = Path.Combine(dir, fileName);
        File.WriteAllBytes(filePath, jpegBytes);
        return new SavedPhotoInfo(filePath, filePath, ContentUri: null, jpegBytes.LongLength);
    }

    public long GetAvailableBytes()
    {
        try
        {
            var path = OperatingSystem.IsAndroidVersionAtLeast(29)
                ? Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? _context.FilesDir!.AbsolutePath
                : GetAppPicturesDirectory();

            Directory.CreateDirectory(path);
            var statFs = new StatFs(path);
            return statFs.AvailableBytes;
        }
        catch
        {
            return 0;
        }
    }

    private string GetAppPicturesDirectory() =>
        _context.GetExternalFilesDir(Android.OS.Environment.DirectoryPictures)?.AbsolutePath
        ?? _context.FilesDir!.AbsolutePath;
}
