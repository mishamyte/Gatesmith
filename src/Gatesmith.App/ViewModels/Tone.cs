namespace Gatesmith.App.ViewModels;

/// <summary>
/// How a thing went, as its mark, badge, dot or card shows it: green, yellow, red, or neither.
/// <see cref="Controls.ToneClasses"/> turns it into the ok, warn or bad class.
/// </summary>
public enum Tone
{
    /// <summary>
    /// Neither good nor bad: a write refused with nothing changed, a session that wrote nothing, a file that may fit, a
    /// note that only informs.
    /// </summary>
    None,

    /// <summary>It worked: green.</summary>
    Ok,

    /// <summary>Not known, or worth a look: yellow.</summary>
    Warn,

    /// <summary>It went wrong: red.</summary>
    Bad,
}
