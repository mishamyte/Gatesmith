namespace Gatesmith.App.Views;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Gatesmith.App.Controls;
using Gatesmith.App.ViewModels;

/// <summary>
/// The shell: a sidebar when wide, a top bar and tabs (class <c>compact</c>) when narrow. The platform's back button
/// goes to <see cref="MainViewModel.Back"/> first.
/// </summary>
public partial class MainView : UserControl
{
    /// <summary>
    /// Below this width the shell is compact: a phone either way up, a tablet held upright, or a narrowed desktop
    /// window. Above it, the sidebar leaves every page's widest row (History's archive) room for its words.
    /// </summary>
    public const double CompactWidth = 1000;

    private TopLevel? top;

    public MainView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        top = TopLevel.GetTopLevel(this);
        if (top is not null)
        {
            top.BackRequested += OnBackRequested;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (top is not null)
        {
            top.BackRequested -= OnBackRequested;
            top = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var compact = e.NewSize.Width < CompactWidth;
        Classes.Set("compact", compact);
        NarrowLayout.SetStacked(this, compact);
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (!e.Handled && DataContext is MainViewModel shell && shell.Back())
        {
            e.Handled = true;
        }
    }
}
