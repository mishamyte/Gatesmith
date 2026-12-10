namespace Gatesmith.App.Localization;

using Avalonia.Data;
using Avalonia.Markup.Xaml;

/// <summary>
/// <c>{l:Tr Key}</c>: the string for Key in the current language, updated when the language changes. The binding
/// listens weakly, so views made and dropped while navigating are not kept alive.
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding($"[{Key}]") { Source = Localizer.Instance, Mode = BindingMode.OneWay };
}
