namespace Gatesmith.App.Controls;

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The top of a page: its <see cref="Title"/>, a read-again button at its right (<see cref="RefreshCommand"/>, shown
/// while <see cref="ShowsRefresh"/> and enabled while <see cref="CanRefresh"/>), the <see cref="Subtitle"/> (the reader
/// read, or what the page is for; hidden while null) and any lines under it (its content).
/// Themes/PageHeader.axaml draws it.
/// </summary>
public sealed class PageHeader : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> SubtitleProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Subtitle));

    public static readonly StyledProperty<ICommand?> RefreshCommandProperty =
        AvaloniaProperty.Register<PageHeader, ICommand?>(nameof(RefreshCommand));

    public static readonly StyledProperty<bool> ShowsRefreshProperty =
        AvaloniaProperty.Register<PageHeader, bool>(nameof(ShowsRefresh));

    public static readonly StyledProperty<bool> CanRefreshProperty =
        AvaloniaProperty.Register<PageHeader, bool>(nameof(CanRefresh), defaultValue: true);

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Subtitle
    {
        get => GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    /// <summary>Gets or sets what the read-again button does.</summary>
    public ICommand? RefreshCommand
    {
        get => GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the read-again button shows: a reader is connected.</summary>
    public bool ShowsRefresh
    {
        get => GetValue(ShowsRefreshProperty);
        set => SetValue(ShowsRefreshProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the read-again button works now: not while busy.</summary>
    public bool CanRefresh
    {
        get => GetValue(CanRefreshProperty);
        set => SetValue(CanRefreshProperty, value);
    }
}
