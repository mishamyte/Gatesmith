namespace Gatesmith.App.Views;

using Avalonia.Controls;

/// <summary>The shell: a sidebar when wide, a top bar and tabs (class <c>compact</c>) when narrow.</summary>
public partial class MainView : UserControl
{
    /// <summary>Below this width the shell is compact: a phone held upright, or a narrow window.</summary>
    public const double CompactWidth = 700;

    public MainView()
    {
        InitializeComponent();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("compact", e.NewSize.Width < CompactWidth);
    }
}
