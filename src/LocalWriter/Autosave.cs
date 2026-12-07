using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal readonly record struct SavePreference(bool Automatic, int Seconds)
{
    internal static readonly SavePreference Default = new(true, 2);
    internal static bool TryInterval(string text, out int seconds) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds) && seconds is >= 1 and <= 300;
}

internal enum DraftDecision { Save, Discard, Cancel }

// Called only on the UI dispatcher. Forced saves and timer saves share one write path.
internal sealed class Autosave<T>
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly Func<T, T> _write;
    private Pending? _pending;
    private long _version;
    private bool _paused;
    private bool _failed;
    private SavePreference _preference = SavePreference.Default;

    private sealed record Pending(Guid WorkId, long Version, T Value, long Started);

    internal Autosave(Func<T, T> write)
    {
        _write = write;
        _timer.Tick += OnTick;
    }

    internal event Action<Guid, T>? Saved;
    internal event Action<Exception>? Failed;
    internal bool HasPending => _pending is not null;
    internal bool Automatic => _preference.Automatic;
    private TimeSpan Delay => TimeSpan.FromSeconds(_preference.Seconds);

    internal void Configure(SavePreference preference)
    {
        if (preference == _preference)
            return;
        _preference = preference;
        if (_pending is { } pending)
            _pending = pending with { Started = Stopwatch.GetTimestamp() };
        _failed = false;
        Arm();
    }

    internal bool FlushWhenAutomatic() => !Automatic || Flush();

    internal bool Leave(Window? owner, Action restore)
    {
        if (Automatic || !HasPending)
            return Flush();
        var decision = owner is MainWindow window ? window.ChooseDraft() : DraftDecision.Cancel;
        if (decision == DraftDecision.Save)
            return Flush();
        if (decision == DraftDecision.Cancel)
            return false;
        Discard(_pending!.WorkId);
        restore();
        return true;
    }

    internal void Queue(Guid workId, T value)
    {
        if (_pending is { } old && old.WorkId == workId && EqualityComparer<T>.Default.Equals(old.Value, value))
            return;
        long started = _pending is { } current && current.WorkId == workId ? current.Started : Stopwatch.GetTimestamp();
        _pending = new Pending(workId, ++_version, value, started);
        Arm();
    }

    internal void SetPaused(bool paused)
    {
        _paused = paused;
        Arm();
    }

    internal bool Flush()
    {
        _timer.Stop();
        var request = _pending;
        if (request is null)
            return true;
        if (_paused)
            return false;

        T saved;
        try
        {
            saved = _write(request.Value);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            _failed = true;
            Failed?.Invoke(ex);
            return false;
        }

        if (_pending?.Version == request.Version)
        {
            _failed = false;
            _pending = null;
            Saved?.Invoke(request.WorkId, saved);
        }
        return _pending is null;
    }

    internal void Discard(Guid workId)
    {
        if (_pending?.WorkId != workId)
            return;
        _pending = null;
        _failed = false;
        _timer.Stop();
    }

    private void Arm()
    {
        _timer.Stop();
        if (_paused || _failed || !Automatic || _pending is null)
            return;

        TimeSpan remaining = Delay - Stopwatch.GetElapsedTime(_pending.Started);
        _timer.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!Automatic)
            return;
        if (_pending is not null && Stopwatch.GetElapsedTime(_pending.Started) < Delay)
            Arm();
        else
            Flush();
    }
}
