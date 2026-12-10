namespace Gatesmith.App.ViewModels;

using Avalonia.Threading;

/// <summary>
/// Where whatever a view calls synchronously sends its work. Every gesture reaches a view model through a two-way
/// binding's setter (a click, a key, a drag, a screen reader's call), but Avalonia drops whatever a binding's setter
/// throws, and UI Automation whatever its call throws. So a setter only posts its work, and a command is async: an
/// error in a dispatcher job or an async command reaches the crash handler. <c>ViewModelTests</c> checks both.
/// </summary>
internal static class FromView
{
    public static void Apply(Action work) => Dispatcher.UIThread.Post(work);
}
