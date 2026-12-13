namespace AcrylicDesktop.DataSources.Abstractions;

/// <summary>
/// Common lifecycle contract for background data sources.
/// Implementations must not reference or manipulate UI controls.
/// </summary>
public interface IDataSource : IDisposable
{
    string SourceId { get; }
    void Start();
    void Stop();
    void RefreshNow();
}
