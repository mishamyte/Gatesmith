namespace Gatesmith.App.Localization;

using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

/// <summary>
/// <c>{l:Tr Key}</c>: the string for Key in the current language, updated when the language changes. The binding
/// listens weakly, so views made and dropped while navigating are not kept alive. It is made from a C# expression, not
/// a path: a path binding finds the indexer by name, in metadata the native build drops. Making one is slow (it runs
/// part of the expression and finds the indexer by reflection), so each key gets one binding, shared by every view.
/// One that fails shows the key rather than nothing (and Avalonia logs why).
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    /// <summary>Used on the UI thread only (<see cref="ProvideValue"/> checks), so it needs no lock.</summary>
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
