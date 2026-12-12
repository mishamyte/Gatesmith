namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Changes as rows (ChangeRowTemplate: a field, before and after) under a <see cref="Caption"/>. With no rows it shows
/// <see cref="EmptyText"/> instead, or nothing at all while that is null. The <c>asked</c> class makes the fields stand
/// out (what a review sends), <c>also</c> mutes them (what the write sets besides). Themes/ChangeList.axaml draws it.
/// </summary>
public sealed class ChangeList : ItemsControl
{
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<ChangeList, string?>(nameof(Caption));

    public static readonly StyledProperty<string?> EmptyTextProperty =
        AvaloniaProperty.Register<ChangeList, string?>(nameof(EmptyText));

    public static readonly DirectProperty<ChangeList, string?> HeadingProperty =
        AvaloniaProperty.RegisterDirect<ChangeList, string?>(nameof(Heading), l => l.Heading);

    private string? heading;

    public ChangeList()
    {
        ShowCount();
    }

    /// <summary>Gets or sets the line above the rows; none when null.</summary>
    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>Gets or sets what shows when there are no rows; when null, an empty list hides.</summary>
    public string? EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>
    /// Gets the line shown above the rows: the <see cref="Caption"/>, or with no rows the <see cref="EmptyText"/>; none
    /// when null.
    /// </summary>
    public string? Heading
    {
        get => heading;
        private set => SetAndRaise(HeadingProperty, ref heading, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemCountProperty || change.Property == EmptyTextProperty
            || change.Property == CaptionProperty)
        {
            ShowCount();
        }
    }

    /// <summary>Sets the <see cref="Heading"/>, and <c>:blank</c> while nothing shows at all.</summary>
    private void ShowCount()
    {
        Heading = ItemCount == 0 ? EmptyText : Caption;
        PseudoClasses.Set(":blank", ItemCount == 0 && EmptyText is null);
    }
}
