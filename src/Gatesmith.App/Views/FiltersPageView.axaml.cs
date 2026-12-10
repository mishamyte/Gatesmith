namespace Gatesmith.App.Views;

using Avalonia.Controls;
using Avalonia.Interactivity;

public partial class FiltersPageView : UserControl
{
    public FiltersPageView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// With automatic setup on offer, Start takes the focus, so Enter starts it as the helper says, rather than going
    /// to the navigation button that opened the page.
    /// </summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (this.FindControl<Button>("Start") is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } start)
        {
            start.Focus();
        }
    }
}
