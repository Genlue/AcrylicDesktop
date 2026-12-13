using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.FocusTimer;

public sealed record FocusTimerSnapshot(
    bool IsRunning,
    bool IsBreak,
    int TotalSeconds,
    int RemainingSeconds,
    int CompletedSessions)
{
    public string FormattedTime => $"{RemainingSeconds / 60:00}:{RemainingSeconds % 60:00}";
    public double Progress => TotalSeconds > 0 ? Math.Clamp(1.0 - (RemainingSeconds / (double)TotalSeconds), 0.0, 1.0) : 0.0;
}

/// <summary>
/// Shared Pomodoro / Focus countdown data source synchronized across Desktop and Sidebar.
/// </summary>
public sealed class FocusTimerDataSource : ObservableDataSource<FocusTimerSnapshot>
{
    private readonly object _sync = new();
    private Timer? _timer;
    private bool _isRunning;
    private bool _isBreak;
    private int _focusMinutes = 25;
    private int _breakMinutes = 5;
    private int _totalSeconds = 25 * 60;
    private int _remainingSeconds = 25 * 60;
    private int _completedSessions;

    public override string SourceId => "focus-timer";

    public FocusTimerDataSource()
        : base(new FocusTimerSnapshot(false, false, 25 * 60, 25 * 60, 0))
    {
    }

    public override void Start()
    {
        if (_timer != null) return;
        _timer = new Timer(_ => OnTick(), null, 1000, 1000);
    }

    public override void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void ToggleStartPause()
    {
        lock (_sync)
        {
            _isRunning = !_isRunning;
        }
        PublishCurrent();
    }

    public void Reset()
    {
        lock (_sync)
        {
            _isRunning = false;
            _totalSeconds = (_isBreak ? _breakMinutes : _focusMinutes) * 60;
            _remainingSeconds = _totalSeconds;
        }
        PublishCurrent();
    }

    public void SetFocusMinutes(int minutes)
    {
        lock (_sync)
        {
            _isRunning = false;
            _isBreak = false;
            _focusMinutes = Math.Clamp(minutes, 1, 120);
            _totalSeconds = _focusMinutes * 60;
            _remainingSeconds = _totalSeconds;
        }
        PublishCurrent();
    }

    public void SwitchMode(bool isBreak)
    {
        lock (_sync)
        {
            _isRunning = false;
            _isBreak = isBreak;
            _totalSeconds = (_isBreak ? _breakMinutes : _focusMinutes) * 60;
            _remainingSeconds = _totalSeconds;
        }
        PublishCurrent();
    }

    private void OnTick()
    {
        bool changed = false;
        lock (_sync)
        {
            if (!_isRunning) return;
            if (_remainingSeconds > 0)
            {
                _remainingSeconds--;
                changed = true;
            }

            if (_remainingSeconds == 0)
            {
                _isRunning = false;
                if (!_isBreak)
                {
                    _completedSessions++;
                    _isBreak = true;
                    _totalSeconds = _breakMinutes * 60;
                }
                else
                {
                    _isBreak = false;
                    _totalSeconds = _focusMinutes * 60;
                }
                _remainingSeconds = _totalSeconds;
                changed = true;
            }
        }

        if (changed)
        {
            PublishCurrent();
        }
    }

    private void PublishCurrent()
    {
        FocusTimerSnapshot snap;
        lock (_sync)
        {
            snap = new FocusTimerSnapshot(_isRunning, _isBreak, _totalSeconds, _remainingSeconds, _completedSessions);
        }
        Publish(snap);
    }
}
