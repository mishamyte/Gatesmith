namespace Gatesmith.App.ViewModels;

using Avalonia.Threading;

/// <summary>
/// Where a two-way binding's setter sends its work. Every gesture reaches the view model through the binding (a click,
/// a key, a drag, a screen reader's call), but Avalonia drops whatever a binding's setter throws, and UI Automation
/// whatever its call throws. So a setter only posts its work: an error in a dispatcher job reaches the crash handler.
/// </summary>
internal static class FromBinding
{
    public static void Apply(Action work) => Dispatcher.UIThread.Post(work);
}
