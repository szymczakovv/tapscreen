using System.IO;
using Windows.Media.Control;
using Windows.Storage.Streams;
using S = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
namespace Panel;

public sealed class Media
{
    public sealed record State(string Title, string Artist, byte[]? Cover, bool Playing, long Pos, long Dur, DateTime At)
    {
        public long Now => Math.Clamp(Playing ? Pos + (long)(DateTime.UtcNow - At).TotalMilliseconds : Pos, 0, Math.Max(Dur, 0));
    }

    public State? Current { get; private set; }
    public event Action? Changed;
    GlobalSystemMediaTransportControlsSessionManager? _m;
    S? _s;
    string _key = "";
    byte[]? _cover;
    readonly SemaphoreSlim _one = new(1);
    int _again;

    public async Task Start()
    {
        try
        {
            _m = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _m.SessionsChanged += (_, _) => Pick();
            Pick();
        }
        catch (Exception e)
        {
            Log.Write("media: " + e.Message);
        }
    }

    void Pick()
    {
        try
        {
            var s = _m!.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
            if (s != null && _s != null && ReferenceEquals(s, _s))
                return;
            _s = s;
            if (s != null)
            {
                s.MediaPropertiesChanged += (_, _) => _ = Read();
                s.PlaybackInfoChanged += (_, _) => _ = Read();
                s.TimelinePropertiesChanged += (_, _) => _ = Read();
            }
            _ = Read();
        }
        catch (Exception e)
        {
            Log.Write("media pick: " + e.Message);
        }
    }

    public async Task Read()
    {
        if (Interlocked.Exchange(ref _again, 1) == 1)
            return;
        await _one.WaitAsync();
        Interlocked.Exchange(ref _again, 0);
        try
        {
            var s = _s;
            if (s == null)
            {
                if (Current != null)
                {
                    Current = Current with { Playing = false, Pos = Current.Now, At = DateTime.UtcNow };
                    Changed?.Invoke();
                }
                return;
            }
            var p = await s.TryGetMediaPropertiesAsync();
            var i = s.GetPlaybackInfo();
            var t = s.GetTimelineProperties();
            if (p == null || string.IsNullOrEmpty(p.Title))
                return;
            var key = p.Title + "\n" + p.Artist + "\n" + p.AlbumTitle;
            if (key != _key || _cover == null)
            {
                byte[]? c = null;
                for (int n = 0; n < 4 && c == null; n++)
                {
                    if (n > 0)
                    {
                        await Task.Delay(250);
                        p = await s.TryGetMediaPropertiesAsync();
                    }
                    try
                    {
                        if (p.Thumbnail != null)
                        {
                            using var r = await p.Thumbnail.OpenReadAsync();
                            using var m = new MemoryStream();
                            await r.AsStreamForRead().CopyToAsync(m);
                            c = m.ToArray();
                        }
                    }
                    catch
                    {
                    }
                }
                _cover = c;
                _key = key;
            }
            bool play = i?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var at = t.LastUpdatedTime.UtcDateTime;
            if (at.Year < 2020)
                at = DateTime.UtcNow;
            Current = new State(p.Title, p.Artist, _cover, play, (long)t.Position.TotalMilliseconds,
                                (long)(t.EndTime - t.StartTime).TotalMilliseconds, at);
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Log.Write("media read: " + e.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    public bool Has => _s != null;

    public async Task Toggle()
    {
        if (_s != null)
            await _s.TryTogglePlayPauseAsync();
    }

    public async Task Next()
    {
        if (_s != null)
            await _s.TrySkipNextAsync();
    }

    public async Task Prev()
    {
        if (_s != null)
            await _s.TrySkipPreviousAsync();
    }

    public async Task Seek(double f)
    {
        if (_s != null && Current is { Dur : > 0 } c)
        {
            await _s.TryChangePlaybackPositionAsync((long)(c.Dur * f) * 10000);
            await Task.Delay(150);
            await Read();
        }
    }
}
