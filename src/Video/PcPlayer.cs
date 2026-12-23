using System.Runtime.InteropServices;
using Windows.Media.Control;
namespace Knobwave.Video;

/// The player on the PC that a video on the deck belongs to.
public interface IPcPlayer : IDisposable
{
    string Title { get; } bool Playing { get; } double At { get; } double Length { get; } double Rate { get; }
    /// Its tab or browser was closed.
    bool Gone { get; }
    event Action? Changed;
    Task<bool> Play(); Task<bool> Pause(); Task<bool> Seek(double t);
}

/// One browser's entry in Windows' media controls. Windows says when something changes, nothing is polled.
sealed class PcPlayer : IPcPlayer
{
    readonly GlobalSystemMediaTransportControlsSession s; readonly Func<string, bool> open; readonly string app; volatile string title;
    public event Action? Changed;

    public PcPlayer(GlobalSystemMediaTransportControlsSession session, string title, Func<string, bool> open)
    {
        s = session; this.title = title; this.open = open; app = s.SourceAppUserModelId;
        s.PlaybackInfoChanged += Info; s.TimelinePropertiesChanged += Time; s.MediaPropertiesChanged += Properties;
    }
    public void Dispose() { s.PlaybackInfoChanged -= Info; s.TimelinePropertiesChanged -= Time; s.MediaPropertiesChanged -= Properties; }
    void Info(GlobalSystemMediaTransportControlsSession _, PlaybackInfoChangedEventArgs e) => Changed?.Invoke();
    void Time(GlobalSystemMediaTransportControlsSession _, TimelinePropertiesChangedEventArgs e) => Changed?.Invoke();
    async void Properties(GlobalSystemMediaTransportControlsSession _, MediaPropertiesChangedEventArgs e)
    {
        try { if ((await s.TryGetMediaPropertiesAsync())?.Title is { Length: > 0 } t) title = t; } catch (Exception) { } // just closed
        Changed?.Invoke();
    }
    static T Try<T>(Func<T> read, T otherwise) { try { return read(); } catch (COMException) { return otherwise; } }

    public string Title => title;
    public bool Playing => Try(() => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, false);
    public double Rate => Try(() => s.GetPlaybackInfo()?.PlaybackRate, null) is > 0 and { } r ? r : 1;
    public double Length => Try(() => s.GetTimelineProperties().EndTime.TotalSeconds, 0);
    public bool Gone => Try(() => s.GetPlaybackInfo()?.PlaybackStatus is null or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed, true) || !open(app);
    /// Windows holds the position of the last change; run it forward from there.
    public double At => Try(() =>
    {
        var t = s.GetTimelineProperties(); if (!Playing || t.LastUpdatedTime.Year < 2000) return t.Position.TotalSeconds;
        double at = t.Position.TotalSeconds + (DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds * Rate; return t.EndTime > TimeSpan.Zero && at > t.EndTime.TotalSeconds ? t.Position.TotalSeconds : Math.Max(0, at);
    }, 0);

    static async Task<bool> Ask(Func<Windows.Foundation.IAsyncOperation<bool>> what) { try { return await what(); } catch (COMException) { return false; } }
    public Task<bool> Play() => Ask(s.TryPlayAsync); public Task<bool> Pause() => Ask(s.TryPauseAsync);
    public Task<bool> Seek(double t) => Ask(() => s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(Math.Max(0, t)).Ticks));
}
