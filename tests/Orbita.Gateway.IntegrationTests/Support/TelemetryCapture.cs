using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Escuta as métricas e os spans do Gateway (e os do ASP.NET Core, para checar o pai) durante um teste.</summary>
public sealed class TelemetryCapture : IDisposable
{
    public sealed record Sample(string Instrument, double Value, Dictionary<string, object?> Tags);

    private readonly object _lock = new();
    private readonly List<Sample> _samples = [];
    private readonly List<Activity> _activities = [];
    private readonly MeterListener _meters = new();
    private readonly ActivityListener _spans;

    public TelemetryCapture()
    {
        _meters.InstrumentPublished = (i, l) => { if (i.Meter.Name == "Orbita.Gateway") l.EnableMeasurementEvents(i); };
        _meters.SetMeasurementEventCallback<long>((i, v, tags, _) => Add(i, v, tags));
        _meters.SetMeasurementEventCallback<double>((i, v, tags, _) => Add(i, v, tags));
        _meters.Start();
        _spans = new ActivityListener
        {
            ShouldListenTo = s => s.Name is "Orbita.Gateway" or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (_lock) _activities.Add(a); },
        };
        ActivitySource.AddActivityListener(_spans);
    }

    private void Add(Instrument i, double v, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var d = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
        lock (_lock) _samples.Add(new Sample(i.Name, v, d));
    }

    /// <summary>Medições de um Tenant (as de retries não têm Tenant: use <see cref="Where"/>).</summary>
    public List<Sample> ForTenant(string tenant, string? instrument = null) =>
        Where(s => (instrument is null || s.Instrument == instrument) && s.Tags.GetValueOrDefault("tenant_id") as string == tenant);

    public List<Sample> Where(Func<Sample, bool> predicate) { lock (_lock) return _samples.Where(predicate).ToList(); }

    public List<Activity> Spans(Func<Activity, bool> predicate) { lock (_lock) return _activities.Where(predicate).ToList(); }

    public static string? Tag(Activity a, string key) => a.GetTagItem(key)?.ToString();

    public void Dispose() { _meters.Dispose(); _spans.Dispose(); }
}
