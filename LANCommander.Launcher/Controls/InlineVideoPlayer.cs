using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using LANCommander.Launcher.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Controls;

/// <summary>
/// Shows a still frame of a video file, rendered directly to the Avalonia render surface: the
/// video plays muted until its first frame is drawn and then stays paused. It plays with sound
/// only when clicked, in the lightbox. The output preserves the source video's aspect ratio
/// (uniform stretch, centred within the control bounds).
/// </summary>
public class InlineVideoPlayer : Control, IDisposable, ICarouselPlaybackItem
{
    public static readonly StyledProperty<string?> VideoPathProperty =
        AvaloniaProperty.Register<InlineVideoPlayer, string?>(nameof(VideoPath));

    public string? VideoPath
    {
        get => GetValue(VideoPathProperty);
        set => SetValue(VideoPathProperty, value);
    }

    /// <summary>
    /// Plays whenever attached, for hosts that aren't a carousel (e.g. a grid) and so never call
    /// <see cref="SetCarouselActive"/>. Detaching still stops playback.
    /// </summary>
    public static readonly StyledProperty<bool> PlaysWhenAttachedProperty =
        AvaloniaProperty.Register<InlineVideoPlayer, bool>(nameof(PlaysWhenAttached));

    public bool PlaysWhenAttached
    {
        get => GetValue(PlaysWhenAttachedProperty);
        set => SetValue(PlaysWhenAttachedProperty, value);
    }

    private VideoFrameRenderer? _renderer;
    private bool _isAttached;
    private bool _disposed;
    private bool _stillShown;

    /// <summary>
    /// Whether the carousel currently considers this item visible. Playback only
    /// runs while both visible and attached, so off-screen videos don't decode.
    /// </summary>
    private bool _isActive;

    /// <summary>Whether a LibVLC player (and its frame buffers) currently exists for this control.</summary>
    internal bool HasRenderer => _renderer != null;

    static InlineVideoPlayer()
    {
        AffectsRender<InlineVideoPlayer>(VideoPathProperty);
    }

    // ── Layout ───────────────────────────────────────────────────────────

    protected override Size MeasureOverride(Size availableSize) => availableSize;

    // ── Lifecycle ────────────────────────────────────────────────────────

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == VideoPathProperty)
        {
            StopPlayback();

            var path = change.GetNewValue<string?>();
            if (!string.IsNullOrEmpty(path) && _isAttached && _isActive)
                StartPlayback(path);
        }
        else if (change.Property == PlaysWhenAttachedProperty && change.GetNewValue<bool>() && _isAttached)
        {
            // A style can set this after the control is already attached.
            SetCarouselActive(true);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;

        if (PlaysWhenAttached)
            _isActive = true;

        // Playback is started by the carousel via SetCarouselActive once it has
        // determined which items are on-screen.
        if (_isActive && !string.IsNullOrEmpty(VideoPath) && _renderer == null)
            StartPlayback(VideoPath);
    }

    // ── Carousel visibility ──────────────────────────────────────────────

    /// <summary>
    /// Called by the carousel to indicate whether this item is on-screen.
    /// Visible items get their still frame (creating the renderer lazily); off-screen
    /// items pause so they stop decoding frames and consuming CPU.
    /// </summary>
    public void SetCarouselActive(bool active)
    {
        if (_isActive == active)
            return;

        _isActive = active;

        if (!_isAttached || _disposed)
            return;

        if (active)
        {
            // Once the still frame is shown there is nothing more to decode
            if (_renderer == null && !string.IsNullOrEmpty(VideoPath))
                StartPlayback(VideoPath);
            else if (_renderer != null && !_stillShown)
                _renderer.Player?.SetPause(false);
        }
        else
        {
            _renderer?.Player?.SetPause(true);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        StopPlayback();
        base.OnDetachedFromVisualTree(e);
    }

    // ── Playback lifecycle ───────────────────────────────────────────────

    private void StartPlayback(string path)
    {
        try
        {
            // Constrain render to carousel slot size while preserving aspect ratio.
            _stillShown = false;
            _renderer = new VideoFrameRenderer(maxWidth: 384, maxHeight: 216);
            _renderer.FrameReady += OnFrameReady;
            _renderer.Play(path, muted: true, loop: false);
        }
        catch (Exception ex)
        {
            // LibVLC initialisation may fail — control remains blank.
            App.Services?.GetService<ILogger<InlineVideoPlayer>>()?.LogError(ex, "Could not play video {Path}", path);
        }
    }

    private void StopPlayback()
    {
        if (_renderer != null)
        {
            _renderer.FrameReady -= OnFrameReady;
            _renderer.Dispose();
            _renderer = null;
        }
    }

    private void OnFrameReady()
    {
        // The first frame is the still; pause there so the video doesn't play in the tile
        if (!_stillShown)
        {
            _stillShown = true;
            _renderer?.Player?.SetPause(true);
        }

        InvalidateVisual();
    }

    // ── Rendering ────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        if (_renderer?.Bitmap is not { } bmp) return;

        var srcW = (double)bmp.PixelSize.Width;
        var srcH = (double)bmp.PixelSize.Height;
        var dstW = Bounds.Width;
        var dstH = Bounds.Height;

        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0) return;

        // Uniform stretch: scale to fit, preserving aspect ratio, centred.
        var scale = Math.Min(dstW / srcW, dstH / srcH);
        var scaledW = srcW * scale;
        var scaledH = srcH * scale;
        var offsetX = (dstW - scaledW) / 2;
        var offsetY = (dstH - scaledH) / 2;

        context.DrawImage(
            bmp,
            new Rect(0, 0, srcW, srcH),
            new Rect(offsetX, offsetY, scaledW, scaledH));
    }

    // ── IDisposable ──────────────────────────────────────────────────────

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            StopPlayback();
        }
    }
}
