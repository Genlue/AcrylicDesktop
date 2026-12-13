namespace AcrylicDesktop.Widgets.Abstractions;

/// <summary>
/// Central catalog of available widget definitions supporting category filtering and search.
/// Adding a new widget only requires implementing IWidgetDefinition in a new Widgets/&lt;Name&gt;/ folder and registering it here.
/// </summary>
public sealed class WidgetRegistry
{
    private readonly List<IWidgetDefinition> _ordered = [];
    private readonly Dictionary<string, IWidgetDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);

    public void Register(IWidgetDefinition definition)
    {
        if (!_definitions.ContainsKey(definition.WidgetType))
        {
            _ordered.Add(definition);
        }
        _definitions[definition.WidgetType] = definition;
    }

    public IWidgetDefinition? Get(string widgetType)
    {
        return _definitions.TryGetValue(widgetType, out var def) ? def : null;
    }

    public IReadOnlyList<IWidgetDefinition> All => _ordered;

    public IReadOnlyList<string> GetCategories()
    {
        return _ordered
            .Select(d => d.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<IWidgetDefinition> Query(string? searchText, string? category)
    {
        IEnumerable<IWidgetDefinition> seq = _ordered;
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "全部", StringComparison.OrdinalIgnoreCase))
        {
            seq = seq.Where(d => string.Equals(d.Category, category, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            string q = searchText.Trim();
            seq = seq.Where(d =>
                d.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                d.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                d.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        return seq.ToList();
    }
}
