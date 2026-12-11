namespace Gatesmith.App.Controls;

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The last step before a write: its <see cref="Title"/>, what it sets (the content), a line of <see cref="Help"/>
/// (by default, what Gatesmith does on Apply), then Apply (with a spinner while <see cref="IsBusy"/>) and Back, both
/// off while busy. The buttons are named Apply and Back. Themes/ReviewCard.axaml draws it.
/// </summary>
public sealed class ReviewCard : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(Title));

    public static readonly StyledProperty<string?> HelpProperty =
        AvaloniaProperty.Register<ReviewCard, string?>(nameof(Help));

    public static readonly StyledProperty<ICommand?> ApplyCommandProperty =
        AvaloniaProperty.Register<ReviewCard, ICommand?>(nameof(ApplyCommand));

    public static readonly StyledProperty<ICommand?> BackCommandProperty =
        AvaloniaProperty.Register<ReviewCard, ICommand?>(nameof(BackCommand));

    public static readonly StyledProperty<bool> IsBusyProperty =
        AvaloniaProperty.Register<ReviewCard, bool>(nameof(IsBusy));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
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
}
