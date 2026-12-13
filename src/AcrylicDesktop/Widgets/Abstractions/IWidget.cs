using System.Windows;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.Widgets.Abstractions;

public sealed record WidgetSizePreset(
    string Label,
    int ColumnSpan,
    int RowSpan,
    int SidebarHeightDip = 136);

public sealed record WidgetContext(
    string MonitorStableId,
    string WidgetId,
    string? CustomCity,
    WidgetDataProvider DataProvider);

/// <summary>
/// Resolves shared background data sources for widgets without coupling widgets to Shell internals.
/// </summary>
public sealed class WidgetDataProvider
{
    private readonly Dictionary<Type, IDataSource> _sources = new();

    public void Register<TSource>(TSource instance) where TSource : class, IDataSource
    {
        _sources[typeof(TSource)] = instance;
    }

    public TSource GetRequired<TSource>() where TSource : class, IDataSource
    {
        if (_sources.TryGetValue(typeof(TSource), out var source) && source is TSource typed)
        {
            return typed;
        }
        throw new InvalidOperationException($"Data source '{typeof(TSource).Name}' is not registered.");
    }
}

/// <summary>
/// Contract implemented by each self-contained widget folder under Widgets/.
/// </summary>
public interface IWidgetDefinition
{
    string WidgetType { get; }
    string DisplayName { get; }
    string Category { get; }
    string Description { get; }
    bool SupportsCustomCity { get; }
    int DefaultColumnSpan { get; }
    int DefaultRowSpan { get; }
    IReadOnlyList<WidgetSizePreset> SizePresets { get; }
    FrameworkElement CreateView(WidgetContext context);
}
