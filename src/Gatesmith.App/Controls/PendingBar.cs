namespace Gatesmith.App.Controls;

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// The bar under what the user edits: its <see cref="Text"/> says what is not sent yet, on a yellow tint while
/// <see cref="IsPending"/>, or that nothing is sent until reviewed. Its Discard button drops the edits
/// (<see cref="DiscardCommand"/>, while pending) and its Review button opens their review
/// (<see cref="ReviewCommand"/>, while <see cref="CanReview"/>); <see cref="ReviewText"/> and
/// <see cref="DiscardText"/> name them where Review and Discard do not fit (a parameters card). When
/// <see cref="Stacked"/> (a phone) the buttons go under the text. Themes/PendingBar.axaml draws it.
/// </summary>
public sealed class PendingBar : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<PendingBar, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsPendingProperty =
        AvaloniaProperty.Register<PendingBar, bool>(nameof(IsPending));

    public static readonly StyledProperty<bool> CanReviewProperty =
        AvaloniaProperty.Register<PendingBar, bool>(nameof(CanReview));

    public static readonly StyledProperty<ICommand?> ReviewCommandProperty =
        AvaloniaProperty.Register<PendingBar, ICommand?>(nameof(ReviewCommand));

    public static readonly StyledProperty<ICommand?> DiscardCommandProperty =
        AvaloniaProperty.Register<PendingBar, ICommand?>(nameof(DiscardCommand));

    public static readonly StyledProperty<string?> ReviewTextProperty =
        AvaloniaProperty.Register<PendingBar, string?>(nameof(ReviewText));

    public static readonly StyledProperty<string?> DiscardTextProperty =
        AvaloniaProperty.Register<PendingBar, string?>(nameof(DiscardText));

    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<PendingBar>();

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether there are edits not sent yet.</summary>
    public bool IsPending
    {
        get => GetValue(IsPendingProperty);
        set => SetValue(IsPendingProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the edits can be reviewed.</summary>
    public bool CanReview
    {
        get => GetValue(CanReviewProperty);
        set => SetValue(CanReviewProperty, value);
    }

    public ICommand? ReviewCommand
    {
        get => GetValue(ReviewCommandProperty);
        set => SetValue(ReviewCommandProperty, value);
    }

    public ICommand? DiscardCommand
    {
        get => GetValue(DiscardCommandProperty);
        set => SetValue(DiscardCommandProperty, value);
    }

    /// <summary>Gets or sets the Review button's label (the theme's default: Review).</summary>
    public string? ReviewText
    {
        get => GetValue(ReviewTextProperty);
        set => SetValue(ReviewTextProperty, value);
    }

    /// <summary>Gets or sets the Discard button's label (the theme's default: Discard).</summary>
    public string? DiscardText
    {
        get => GetValue(DiscardTextProperty);
        set => SetValue(DiscardTextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the bar is laid out for a narrow screen.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }
}
