namespace Gatesmith.App.Localization;

using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

/// <summary>
/// <c>{l:Tr Key}</c>: the string for Key in the current language, updated when the language changes. The binding
/// listens weakly, so views made and dropped while navigating are not kept alive. It is made from a C# expression, not
/// a path: a path binding needs code the native build trims away, while the expression names the indexer's getter, so
/// the native build keeps it. Making one walks the expression, so each key's binding serves every view. One that
/// fails shows the key rather than nothing (and Avalonia logs why).
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    /// <summary>Filled on the UI thread only, where views are loaded.</summary>
    private static readonly Dictionary<string, CompiledBinding> Bindings = [];

    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        Dispatcher.UIThread.VerifyAccess();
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
