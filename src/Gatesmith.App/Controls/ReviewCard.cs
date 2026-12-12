namespace Gatesmith.App.Controls;

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The last step before a write: its <see cref="Title"/>, what it sets (the content), a line on what Gatesmith does
/// on Apply (<see cref="Help"/>), then Apply (<see cref="ApplyText"/>, with <see cref="BusyText"/> and a spinner
/// while <see cref="IsBusy"/>) and Back, both off while busy. The texts default to a change's. The buttons are named
/// Apply and Back. Themes/ReviewCard.axaml draws it.
/// </summary>
public sealed class ReviewCard : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(Title));

    public static readonly StyledProperty<ICommand?> ApplyCommandProperty =
        AvaloniaProperty.Register<ReviewCard, ICommand?>(nameof(ApplyCommand));

    public static readonly StyledProperty<ICommand?> BackCommandProperty =
        AvaloniaProperty.Register<ReviewCard, ICommand?>(nameof(BackCommand));

    public static readonly StyledProperty<bool> IsBusyProperty =
        AvaloniaProperty.Register<ReviewCard, bool>(nameof(IsBusy));

    public static readonly StyledProperty<string?> HelpProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(Help));

    public static readonly StyledProperty<string?> ApplyTextProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(ApplyText));

    public static readonly StyledProperty<string?> BusyTextProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(BusyText));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ICommand? ApplyCommand
    {
        get => GetValue(ApplyCommandProperty);
        set => SetValue(ApplyCommandProperty, value);
    }

    public ICommand? BackCommand
    {
        get => GetValue(BackCommandProperty);
        set => SetValue(BackCommandProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the write runs.</summary>
    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    /// <summary>Gets or sets what Gatesmith does on Apply.</summary>
    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    /// <summary>Gets or sets the Apply button's text.</summary>
    public string? ApplyText
    {
        get => GetValue(ApplyTextProperty);
        set => SetValue(ApplyTextProperty, value);
    }

    /// <summary>Gets or sets the Apply button's text while the write runs.</summary>
    public string? BusyText
    {
        get => GetValue(BusyTextProperty);
        set => SetValue(BusyTextProperty, value);
    }
}
