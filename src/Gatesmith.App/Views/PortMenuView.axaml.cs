namespace Gatesmith.App.Views;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Threading;

/// <summary>
/// The port menu (<see cref="ViewModels.MainViewModel.PortChoices"/>), shown in a flyout by the sidebar's status and
/// the phone's port chip: picking a port closes it. The close is posted: closing at once would take the item's command
/// away before the click runs it.
/// </summary>
public partial class PortMenuView : UserControl
{
    public PortMenuView()
    {
        InitializeComponent();
        AddHandler(
            Button.ClickEvent,
            (_, _) =>
            {
                if (this.FindLogicalAncestorOfType<Popup>() is { } popup)
                {
                    Dispatcher.UIThread.Post(popup.Close);
                }
            });
    }
}
