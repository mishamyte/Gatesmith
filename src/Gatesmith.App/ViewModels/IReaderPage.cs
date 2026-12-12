namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;

/// <summary>
/// A page about the reader read last (Settings, Filters, Firmware): what its header and its shared notices
/// (<c>Views/ReaderNoticesView</c>) show.
/// </summary>
public interface IReaderPage
{
    /// <summary>Gets a value indicating whether no reader is connected or connecting: the page asks for one.</summary>
    bool NotConnected { get; }

    /// <summary>Gets a value indicating whether what the page shows may be out of date: read it again.</summary>
    bool IsStale { get; }

    bool IsBusy { get; }

    IAsyncRelayCommand ReadAgainCommand { get; }

    IAsyncRelayCommand GoToReaderCommand { get; }
}
