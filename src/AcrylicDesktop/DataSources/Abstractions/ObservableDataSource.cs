namespace AcrylicDesktop.DataSources.Abstractions;

/// <summary>
/// Thread-safe observable snapshot store for background data sources.
/// </summary>
public abstract class ObservableDataSource<TSnapshot> : IDataSource
{
    private readonly object _sync = new();
    private TSnapshot _current;

    public abstract string SourceId { get; }

    public TSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public event EventHandler<TSnapshot>? SnapshotChanged;

    protected ObservableDataSource(TSnapshot initialSnapshot)
    {
        _current = initialSnapshot;
    }

    protected void Publish(TSnapshot snapshot)
    {
        lock (_sync)
        {
            if (EqualityComparer<TSnapshot>.Default.Equals(_current, snapshot))
            {
                return;
            }
            _current = snapshot;
        }

        SnapshotChanged?.Invoke(this, snapshot);
    }

    public virtual void Start() { }
    public virtual void Stop() { }
    public virtual void RefreshNow() { }
    public virtual void Dispose() => Stop();
}
