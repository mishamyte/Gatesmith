namespace Gatesmith.App.Localization;

using Avalonia.Data;
using Avalonia.Markup.Xaml;

/// <summary>
/// <c>{l:Tr Key}</c>: the string for Key in the current language, updated when the language changes. The binding
/// listens weakly, so views made and dropped while navigating are not kept alive. It is compiled, not reflected: the
/// native build keeps no metadata for a reflection binding to find the indexer by.
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var key = Key;
        return CompiledBinding.Create<Localizer, string>(l => l[key], Localizer.Instance, mode: BindingMode.OneWay);
    }
}
