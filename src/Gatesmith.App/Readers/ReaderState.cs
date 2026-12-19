namespace Gatesmith.App.Readers;

/// <summary>What the reader read last may be doing now, as far as the app knows.</summary>
public enum ReaderState
{
    /// <summary>As read last, or nothing was read.</summary>
    Current,

    /// <summary>
    /// Something was sent since the last read, or the reader answered as another one: it may hold or run something
    /// else.
    /// </summary>
    Stale,

    /// <summary>
    /// The reader stopped answering the idle check (<see cref="ReaderService.QuietSince"/>): its supply or its wiring.
    /// Nothing may change until it answers again, which reads it again.
    /// </summary>
    NotAnswering,

    /// <summary>
    /// An update did not finish: the reader may wait in update mode, and an update may start again on it.
    /// </summary>
    UpdateMode,

    /// <summary>
    /// An update did not finish and the reader may wait in update mode, but no update can start on it here: the
    /// connection closed, or its record stopped.
    /// </summary>
    UpdateModeStuck,

    /// <summary>
    /// A firmware update runs on it now (<see cref="ReaderService.IsFlashing"/>): nothing else may start until it ends.
    /// It takes the place of any other state meanwhile; <see cref="ReaderService.IsStale"/> tells whether the read is
    /// out of date.
    /// </summary>
    Updating,
}
