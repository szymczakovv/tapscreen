using Panel.Battery;
namespace Panel;

public sealed class Batteries
{
    public sealed record One(int Percent, bool Charging);
    public readonly One?[] Now = new One?[3];
    public event Action? Changed;
    public Func<string> Headphones = () => "";
    public string PlayingOn = "";
    readonly IBatteryProvider _mouse = new EndorfyMouseProvider(), _arctis = new ArctisPlusProvider();
    IBatteryProvider? _pods;
    readonly int[] _miss = new int[3];
    readonly SemaphoreSlim _go = new(0);
    public void Start() => _ = Task.Factory.StartNew(
        () =>
        {
            try
            {
                _pods = new AirPodsProvider();
            }
            catch (Exception e)
            {
                Log.Write("airpods: " + e.Message);
            }
            while (true)
            {
                var a = Poll(_arctis);
                var p = _pods == null ? null : Poll(_pods);
                var w = Headphones();
                bool pods = w.Contains("AirPods") || (!w.Contains("Arctis") && PlayingOn.Contains("AirPods"));
                Set(0, w.Contains("AirPods") ? p : w.Contains("Arctis") ? a : pods ? p ?? a : a ?? p);
                Set(1, Poll(_mouse));
                _go.Wait(_miss[1] is > 0 and < 3 ? 15000 : 60000);
            }
        },
        TaskCreationOptions.LongRunning);
    public void Again() => _go.Release();

    static One? Poll(IBatteryProvider b)
    {
        try
        {
            return b.Poll() is
            {
            }
            r ? new One(r.Percent, r.Charging) : null;
        }
        catch (Exception e)
        {
            Log.Write("battery: " + e.Message);
            return null;
        }
    }

    void Set(int i, One? v)
    {
        // a sleeping mouse sometimes skips an answer
        if (v == null && Now[i] != null && ++_miss[i] < 3)
            return;
        if (v != null)
            _miss[i] = 0;
        if (Now[i] != v)
        {
            Now[i] = v;
            Changed?.Invoke();
        }
    }
}
