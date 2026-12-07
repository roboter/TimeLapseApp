namespace TimeLapseApp.Camera;

/// <summary>
/// Represents a selectable physical/logical camera reported by Android Camera2.
/// </summary>
public sealed record CameraOption(string CameraId, string DisplayName, bool IsBackFacing);
