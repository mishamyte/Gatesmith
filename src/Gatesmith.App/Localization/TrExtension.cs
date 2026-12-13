namespace Gatesmith.App.Localization;

using Avalonia.Data;
using Avalonia.Markup.Xaml;

/// <summary>
/// <c>{l:Tr Key}</c>: the string for Key in the current language, updated when the language changes. The binding
/// listens weakly, so views made and dropped while navigating are not kept alive. It is made from a C# expression, not
/// a path: the expression holds the indexer's getter, which the native build keeps, while a path binding looks the
/// indexer up by name in metadata the native build drops. Making one reads the expression, so each key's serves every
/// view; one that fails shows the key rather than nothing.
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    /// <summary>Filled on the UI thread, where views are loaded.</summary>
    private static readonly Dictionary<string, CompiledBinding> Bindings = [];

    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var key = Key;
        if (!Bindings.TryGetValue(key, out var binding))
        {
            binding = CompiledBinding.Create<Localizer, string>(
                l => l[key], Localizer.Instance, mode: BindingMode.OneWay, fallbackValue: key);
            Bindings.Add(key, binding);
        }

        return binding;
    }
}
