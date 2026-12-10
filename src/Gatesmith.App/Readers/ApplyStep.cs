namespace Gatesmith.App.Readers;

/// <summary>The steps of applying a change, in order.</summary>
public enum ApplyStep
{
    /// <summary>The current settings are saved as a backup in the session record.</summary>
    Save,

    /// <summary>The reader is read again and must still hold what the change was based on.</summary>
    Check,

    /// <summary>The change is sent, once.</summary>
    Send,

    /// <summary>The reader is read back and must hold what was sent.</summary>
    Confirm,
}
