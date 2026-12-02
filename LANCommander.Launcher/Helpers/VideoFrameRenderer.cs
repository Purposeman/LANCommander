using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Helpers;

/// <summary>
/// Renders video frames from LibVLC into an Avalonia <see cref="WriteableBitmap"/>.
/// Uses <c>SetVideoFormatCallbacks</c> so the bitmap dimensions match the
/// source video's native aspect ratio (optionally constrained to a max size).
/// </summary>
internal sealed class VideoFrameRenderer : IFrameAnimation
{
    private static LibVLC? s_libVLC;
    private static bool s_initAttempted;
    private static bool s_available;
    private static bool s_libVlcResolverSet;

    /// <summary>
    /// Returns <c>true</c> if libvlc native libraries were loaded successfully.
    /// On Linux and macOS this requires VLC to be installed on the system.
    /// </summary>
    public static bool IsAvailable
    {
        get
        {
            if (!s_initAttempted)
            {
                s_initAttempted = true;
                try
                {
                    _ = SharedLibVLC;
                    s_available = true;
                }
                catch (Exception ex)
                {
                    s_available = false;

                    // Without this a missing or broken libvlc just means no videos, with nothing to say why
                    App.Services?.GetService<ILogger<VideoFrameRenderer>>()?.LogError(ex,
                        "Could not load libvlc (bundled: {BundledPath}), so videos can't play", GetBundledLibVlcPath() ?? "none");
                }
            }

            return s_available;
        }
    }

    /// <summary>
    /// Returns the directory containing bundled libvlc native libraries for the
    /// current OS/architecture, or <c>null</c> if no bundled copy exists.
    /// Convention: &lt;AppDir&gt;/libvlc/&lt;rid&gt;/ (e.g. libvlc/linux-x64/).
    /// </summary>
    private static string? GetBundledLibVlcPath()
    {

        string rid;
        if (OperatingSystem.IsLinux())
            rid = RuntimeInformation.OSArchitecture == Architecture.Arm64
                ? "linux-arm64"
                : "linux-x64";
        else if (OperatingSystem.IsMacOS())
            rid = RuntimeInformation.OSArchitecture == Architecture.Arm64
                ? "osx-arm64"
                : "osx-x64";
        else
            return null; // Windows package handled by VideoLAN.LibVLC.Windows NuGet targets

        // A single-file build (the AppImage) runs from a temporary extraction directory, while
        // libvlc stays next to the executable, so look there too.
        var appDirs = new[]
        {
            Path.GetDirectoryName(Assembly.GetEntryAssembly()?.Location),
            AppContext.BaseDirectory,
            Path.GetDirectoryName(Environment.ProcessPath),
        };

        foreach (var appDir in appDirs)
        {
            if (string.IsNullOrEmpty(appDir))
                continue;

            var candidate = Path.Combine(appDir, "libvlc", rid);

            if (Directory.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// On Linux, libvlc looks for libvlccore and its plugins where it was installed when built,
    /// not next to itself. Loading libvlccore from the bundle first satisfies libvlc's dependency
    /// on it, and VLC_PLUGIN_PATH points VLC at the bundled plugins. LibVLCSharp refuses a libvlc
    /// directory on Linux, so libvlc is loaded here and handed to LibVLCSharp's "libvlc" imports.
    /// </summary>
    private static void PrepareBundledLinuxLibVlc(string bundledPath)
    {
        var pluginPath = Path.Combine(bundledPath, "plugins");

        // Set in the native environment: on Linux, Environment.SetEnvironmentVariable only changes
        // .NET's own copy, which libvlc doesn't read. Overwrite 0 keeps one set by the user.
        if (Directory.Exists(pluginPath))
            setenv("VLC_PLUGIN_PATH", pluginPath, 0);

        var libVlcCore = Path.Combine(bundledPath, "libvlccore.so.9");

        if (File.Exists(libVlcCore))
            NativeLibrary.Load(libVlcCore);

        // The PulseAudio output plugin links this helper; without it VLC falls back to ALSA
        var libVlcPulse = Path.Combine(bundledPath, "libvlc_pulse.so.0");

        if (File.Exists(libVlcPulse))
            NativeLibrary.Load(libVlcPulse);

        var libVlc = NativeLibrary.Load(Path.Combine(bundledPath, "libvlc.so.5"));

        // An assembly takes one resolver, and a failed initialisation can bring us back here
        if (s_libVlcResolverSet)
            return;

        NativeLibrary.SetDllImportResolver(typeof(LibVLC).Assembly,
            (name, _, _) => name == "libvlc" ? libVlc : IntPtr.Zero);

        s_libVlcResolverSet = true;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int setenv(string name, string value, int overwrite);

    internal static LibVLC SharedLibVLC
    {
        get
        {
            if (s_libVLC == null)
            {
                var bundledPath = GetBundledLibVlcPath();

                Logger?.LogDebug("Loading libvlc (bundled: {BundledPath})", bundledPath ?? "none");
                if (bundledPath != null)
                {
                    if (OperatingSystem.IsLinux())
                    {
                        PrepareBundledLinuxLibVlc(bundledPath);
                        Core.Initialize();
                    }
                    else
                    {
                        Core.Initialize(bundledPath);
                    }
                }

                s_libVLC = new LibVLC("--quiet", "--no-video-title-show");
                s_libVLC.Log += OnLibVlcLog;
            }

            return s_libVLC;
        }
    }

    /// <summary>
    /// Passes libvlc's warnings and errors to the launcher log. Without them a video that fails
    /// to play (a missing codec, audio output or library) leaves nothing to go on.
    /// </summary>
    private static void OnLibVlcLog(object? sender, LogEventArgs e)
    {
        if (e.Level < LibVLCSharp.Shared.LogLevel.Warning)
            return;

        // Each player looks up settings of modules that aren't shipped (filters, subtitles)
        if (e.Message.StartsWith("option ") && e.Message.EndsWith(" does not exist"))
            return;

        var logger = Logger;

        if (e.Level == LibVLCSharp.Shared.LogLevel.Error)
            logger?.LogError("libvlc {Module}: {Message}", e.Module, e.Message);
        else
            logger?.LogWarning("libvlc {Module}: {Message}", e.Module, e.Message);
    }

    private readonly uint _maxWidth;
    private readonly uint _maxHeight;

    private MediaPlayer? _player;
    private WriteableBitmap? _bitmap;

    /// <summary>
    /// Frame bitmaps LibVLC has finished with (it re-negotiates the format on some streams). Kept
    /// until <see cref="Dispose"/> rather than freed at once: a host may still hold the old one
    /// (the lightbox's canvas does until <see cref="BitmapReady"/> hands it the new one).
    /// </summary>
    private readonly List<WriteableBitmap> _retiredBitmaps = new();
    private IntPtr _buffer;
    private uint _width;
    private uint _height;
    private volatile bool _disposed;
    private int _framesShown;

    private static ILogger? Logger => App.Services?.GetService<ILogger<VideoFrameRenderer>>();

    public WriteableBitmap? Bitmap => _bitmap;
    public MediaPlayer? Player => _player;

    Bitmap? IFrameAnimation.Frame => _bitmap;

    public void SetPaused(bool paused) => _player?.SetPause(paused);

    // LibVLC clamps rates to 1/32..32 itself; clamped here too so a fade's tail is predictable.
    public void SetRate(double rate) => _player?.SetRate((float)Math.Clamp(rate, 1.0 / 32, 32));

    /// <summary>Raised on the UI thread after a new frame has been written to <see cref="Bitmap"/>.</summary>
    public Action? FrameReady { get; set; }

    /// <summary>
    /// Raised on the UI thread once the video format is known and
    /// <see cref="Bitmap"/> has been allocated.
    /// </summary>
    public Action? BitmapReady;

    /// <param name="maxWidth">
    /// Maximum pixel width for the render target. Zero means no constraint
    /// (native resolution). VLC will scale the output while preserving aspect ratio.
    /// </param>
    /// <param name="maxHeight">Same as <paramref name="maxWidth"/> but for height.</param>
    public VideoFrameRenderer(uint maxWidth = 0, uint maxHeight = 0)
    {
        _maxWidth = maxWidth;
        _maxHeight = maxHeight;

        _player = new MediaPlayer(SharedLibVLC);
        _player.SetVideoCallbacks(OnLock, null, OnDisplay);
        _player.SetVideoFormatCallbacks(OnVideoFormat, OnVideoCleanup);

        // State changes, so a video that never starts shows where it stopped
        _player.Playing += (_, _) => Logger?.LogDebug("Video playing");
        _player.Paused += (_, _) => Logger?.LogDebug("Video paused");
        _player.Stopped += (_, _) => Logger?.LogDebug("Video stopped after {Frames} frames", _framesShown);
        _player.EndReached += (_, _) => Logger?.LogDebug("Video ended after {Frames} frames", _framesShown);
        _player.EncounteredError += (_, _) => Logger?.LogError("Video playback failed after {Frames} frames", _framesShown);
    }

    public void Play(string pathOrUrl, bool muted, bool loop, long startTimeMs = 0)
    {
        if (_player == null || _disposed) return;

        var isUrl = pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                 || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        using var media = new Media(SharedLibVLC, pathOrUrl,
            isUrl ? FromType.FromLocation : FromType.FromPath);

        if (muted)
            media.AddOption(":no-audio");

        if (loop)
            media.AddOption(":input-repeat=65535");

        if (startTimeMs > 0)
        {
            var seconds = startTimeMs / 1000.0;
            media.AddOption($":start-time={seconds.ToString("F3", CultureInfo.InvariantCulture)}");
        }

        Logger?.LogDebug("Playing video {Path} (muted: {Muted}, loop: {Loop}, start: {StartMs} ms)", pathOrUrl, muted, loop, startTimeMs);

        _player.Play(media);
    }

    // ── Video-format callback ────────────────────────────────────────────

    private uint OnVideoFormat(ref IntPtr opaque, IntPtr chroma,
        ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // Constrain to max size while preserving aspect ratio.
        if (_maxWidth > 0 && _maxHeight > 0 && (width > _maxWidth || height > _maxHeight))
        {
            var scale = Math.Min((double)_maxWidth / width, (double)_maxHeight / height);
            width = Math.Max(2, (uint)(width * scale));
            height = Math.Max(2, (uint)(height * scale));
        }

        _width = width;
        _height = height;

        Logger?.LogDebug("Video format {Width}x{Height}", width, height);

        // Request BGRA pixel format.
        Marshal.WriteByte(chroma, 0, (byte)'B');
        Marshal.WriteByte(chroma, 1, (byte)'G');
        Marshal.WriteByte(chroma, 2, (byte)'R');
        Marshal.WriteByte(chroma, 3, (byte)'A');

        pitches = width * 4;
        lines = height;

        _buffer = Marshal.AllocHGlobal((int)(width * height * 4));

        // WriteableBitmap allocation is just memory — safe from any thread.
        _bitmap = new WriteableBitmap(
            new PixelSize((int)width, (int)height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed) BitmapReady?.Invoke();
        });

        return 1; // one picture buffer
    }

    private void OnVideoCleanup(ref IntPtr opaque)
    {
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }

        RetireBitmap();
        _width = 0;
        _height = 0;
    }

    private void RetireBitmap()
    {
        if (_bitmap == null)
            return;

        lock (_retiredBitmaps)
            _retiredBitmaps.Add(_bitmap);

        _bitmap = null;
    }

    // ── Frame callbacks ──────────────────────────────────────────────────

    private IntPtr OnLock(IntPtr opaque, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, _buffer);
        return IntPtr.Zero;
    }

    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        if (_disposed || _bitmap == null || _buffer == IntPtr.Zero || _width == 0) return;

        try
        {
            using var fb = _bitmap.Lock();
            unsafe
            {
                Buffer.MemoryCopy(
                    (void*)_buffer,
                    (void*)fb.Address,
                    (long)(fb.RowBytes * fb.Size.Height),
                    _width * _height * 4);
            }
        }
        catch
        {
            // Bitmap may have been disposed during shutdown.
        }

        if (Interlocked.Increment(ref _framesShown) is 1 or 100)
            Logger?.LogDebug("Video frame {Frame} shown", _framesShown);

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed) FrameReady?.Invoke();
        }, DispatcherPriority.Render);
    }

    // ── Disposal ─────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        FrameReady = null;
        BitmapReady = null;

        // Stop() blocks until all callbacks complete — safe to free afterwards.
        _player?.Stop();
        _player?.Dispose();
        _player = null;

        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }

        // The frame bitmaps are native (Skia) memory the GC barely sees; left to finalizers they
        // pile up as videos come and go. Disposed on the UI thread, which is where hosts draw
        // them, so it lands after whatever dropped this renderer (some dispose it off-thread).
        RetireBitmap();

        List<WriteableBitmap> bitmaps;
        lock (_retiredBitmaps)
        {
            bitmaps = new List<WriteableBitmap>(_retiredBitmaps);
            _retiredBitmaps.Clear();
        }

        if (bitmaps.Count > 0)
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var bitmap in bitmaps)
                    bitmap.Dispose();
            });
    }
}
