namespace Gatesmith.App.Views;

using Avalonia.Controls;
using Gatesmith.App.Controls;

/// <summary>The shell: a sidebar when wide, a top bar and tabs (class <c>compact</c>) when narrow.</summary>
public partial class MainView : UserControl
{
    /// <summary>
    /// Below this width the shell is compact: a phone either way up, a tablet held upright, or a narrowed desktop
    /// window. Above it, the sidebar leaves every page's widest row (History's archive) room for its words.
    /// </summary>
    public const double CompactWidth = 1000;

    public MainView()
    {
        InitializeComponent();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var compact = e.NewSize.Width < CompactWidth;
        Classes.Set("compact", compact);
        NarrowLayout.SetStacked(this, compact);
    }
}
