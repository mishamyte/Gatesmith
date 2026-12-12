namespace Gatesmith.App.Views;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The notices a page about the reader shares (<see cref="ViewModels.ConnectedPageViewModel"/>): connect a reader first
/// (<see cref="ConnectText"/>), read it again (<see cref="StaleText"/>), an update running or unfinished
/// (<c>UpdateNote</c>; a way to the Firmware page when an update may start again here), or what the read lacks for the
/// page (<c>ReadNote</c>, with a read-again button).
/// </summary>
public partial class ReaderNoticesView : UserControl
{
    public static readonly StyledProperty<string?> ConnectTextProperty =
        AvaloniaProperty.Register<ReaderNoticesView, string?>(nameof(ConnectText));

    public static readonly StyledProperty<string?> StaleTextProperty =
        AvaloniaProperty.Register<ReaderNoticesView, string?>(nameof(StaleText));

    public ReaderNoticesView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Gets or sets the notice shown while no reader was read and none is connecting: what connecting one gives the
    /// page.
    /// </summary>
    public string? ConnectText
    {
        get => GetValue(ConnectTextProperty);
        set => SetValue(ConnectTextProperty, value);
    }

    /// <summary>Gets or sets why what the page shows may be out of date.</summary>
    public string? StaleText
    {
        get => GetValue(StaleTextProperty);
        set => SetValue(StaleTextProperty, value);
    }
}
