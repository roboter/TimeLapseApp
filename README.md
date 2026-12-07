# TimeLapseApp (.NET 10 Android)

An automatic, hands-free Android time-lapse camera app built with **.NET 10 for Android** (`net10.0-android`) and the **Camera2 API**.

Once camera permission is granted, the app starts capturing JPEG photos automatically in a foreground service without user interaction, displays a thumbnail preview of the latest shot, estimates remaining photo capacity from free device storage, and lets you configure the capture interval (`1s`–`10m`) and camera lens (`Back` / `Front`).

---

## Project Structure

```text
Xamarin/
├── README.md
└── TimeLapseApp/
    ├── TimeLapseApp.sln
    ├── TimeLapseApp.csproj                 # Targets net10.0-android (min SDK 24 / Android 7.0)
    ├── AndroidManifest.xml                 # Camera, foreground service, wake lock, notifications
    ├── Camera/
    │   ├── ICameraCaptureService.cs        # Headless capture abstraction
    │   ├── Camera2CaptureService.cs        # Camera2 session management & auto-recovery
    │   └── CameraCallbacks.cs              # CameraDevice, session, capture & ImageReader callbacks
    ├── Storage/
    │   ├── IPhotoStorage.cs                # JPEG persistence & free-space contract
    │   └── MediaStorePhotoStorage.cs       # MediaStore (API 29+) & app-pictures fallback (API 24–28)
    ├── Services/
    │   ├── AppServices.cs                  # Lightweight composition root
    │   ├── CaptureStatus.cs                # Immutable status & storage estimate snapshot
    │   ├── ICaptureStateStore.cs           # Thread-safe observable state contract
    │   ├── CaptureStateStore.cs            # Lock-protected state store
    │   └── TimeLapseForegroundService.cs   # ForegroundService, PeriodicTimer, WakeLock & notifications
    ├── UI/
    │   └── MainActivity.cs                 # Permissions, auto-start, preview, slider, dropdown, Start/Stop
    └── Resources/
        ├── layout/
        │   └── activity_main.xml           # Main screen layout
        ├── values/
        │   └── strings.xml
        └── mipmap-*/                       # App icons
```

---

## Features

- **Automatic Hands-Free Capture:** Starts capturing immediately on launch once `CAMERA` permission is granted, using a headless `Camera2` session with a dummy `SurfaceTexture` for 3A (auto-exposure / auto-focus / auto-white-balance) convergence.
- **Foreground Service Reliability:** Runs inside `TimeLapseForegroundService` with a partial `WakeLock` and ongoing notification (including a **Stop** action) so capture continues when backgrounded or when the screen turns off.
- **Auto-Recovery:** Resets and re-initializes the `Camera2` session automatically on transient camera disconnects or errors.
- **Live Preview & Capacity Estimate:** Displays a downsampled thumbnail of the last captured photo, total photos captured, free storage space, and approximate remaining photo capacity based on rolling average JPEG size.
- **Configurable Controls:**
  - **Interval Slider:** `1s` to `10m` (`600s`)
  - **Camera Dropdown:** `Back Camera` or `Front Camera`
  - **Start / Stop Buttons:** Pause or resume capture at any time

---

## Prerequisites

- **.NET 10 SDK** (`10.0.x`) with the `android` workload installed
- **Android SDK** (configured in `TimeLapseApp/TimeLapseApp.csproj`, default `C:\Program Files (x86)\Android\android-sdk`)
- **Java JDK 21** (configured in `TimeLapseApp/TimeLapseApp.csproj`, default `C:\Program Files\Android\openjdk\jdk-21.0.8`)
- An Android device (API 24 / Android 7.0+) with USB debugging enabled, or an Android emulator

---

## How to Build & Run

### 1. Build Only

```powershell
dotnet build TimeLapseApp/TimeLapseApp.csproj
```

### 2. Deploy & Run on a Connected Android Device

1. Connect your Android phone via USB with **USB Debugging** enabled and verify `adb` sees it:
   ```powershell
   & "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" devices
   ```
2. Build and install a self-contained Debug APK to the device:
   ```powershell
   dotnet build TimeLapseApp/TimeLapseApp.csproj -t:Install -p:EmbedAssembliesIntoApk=true --no-restore
   ```
3. *(Optional)* Pre-grant the camera permission so no prompt appears on first launch:
   ```powershell
   & "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" shell pm grant com.companyname.TimeLapseApp android.permission.CAMERA
   ```
4. Launch the app:
   ```powershell
   & "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" shell monkey -p com.companyname.TimeLapseApp -c android.intent.category.LAUNCHER 1
   ```

---

## Where Photos Are Saved

- **Android 10+ (API 29+):** Saved to the shared gallery under `Pictures/TimeLapseApp/` via `MediaStore`.
- **Android 7.0–9 (API 24–28):** Saved to the app's external pictures directory:
  `/sdcard/Android/data/com.companyname.TimeLapseApp/files/Pictures/`

To list captured photos on a connected device via `adb`:

```powershell
# Android 7–9:
& "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" shell ls -la /sdcard/Android/data/com.companyname.TimeLapseApp/files/Pictures

# Android 10+:
& "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" shell ls -la /sdcard/Pictures/TimeLapseApp
```
