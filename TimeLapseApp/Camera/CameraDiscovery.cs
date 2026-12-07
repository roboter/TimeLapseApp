using Android.Content;
using Android.Hardware.Camera2;

namespace TimeLapseApp.Camera;

/// <summary>
/// Discovers all available Camera2 devices (including multiple rear/Leica lenses).
/// </summary>
public static class CameraDiscovery
{
    public static IReadOnlyList<CameraOption> GetAvailableCameras(Context context)
    {
        var manager = (CameraManager?)context.GetSystemService(Context.CameraService);
        if (manager is null)
            return [];

        var ids = manager.GetCameraIdList();
        var options = new List<CameraOption>(ids.Length);
        var backIndex = 0;
        var frontIndex = 0;

        foreach (var id in ids)
        {
            var characteristics = manager.GetCameraCharacteristics(id);
            var facingObj = characteristics.Get(CameraCharacteristics.LensFacing);
            var facing = facingObj is Java.Lang.Integer facingInt
                ? (LensFacing)facingInt.IntValue()
                : LensFacing.Back;

            var isBack = facing == LensFacing.Back;
            string baseLabel;
            if (isBack)
            {
                backIndex++;
                baseLabel = backIndex == 1 ? "Back Camera" : $"Back Camera {backIndex}";
            }
            else if (facing == LensFacing.Front)
            {
                frontIndex++;
                baseLabel = frontIndex == 1 ? "Front Camera" : $"Front Camera {frontIndex}";
            }
            else
            {
                baseLabel = "External Camera";
            }

            if (IsMonochrome(characteristics))
                baseLabel += " (Mono)";

            options.Add(new CameraOption(id, $"{baseLabel} (ID {id})", isBack));
        }

        return options;
    }

    private static bool IsMonochrome(CameraCharacteristics characteristics)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
            return false;

        try
        {
            var caps = characteristics.Get(CameraCharacteristics.RequestAvailableCapabilities)?.ToArray<int>();
            return caps is not null && caps.Contains((int)RequestAvailableCapabilities.Monochrome);
        }
        catch
        {
            return false;
        }
    }
}
