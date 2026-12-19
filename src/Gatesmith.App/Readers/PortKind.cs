namespace Gatesmith.App.Readers;

/// <summary>What is on a <see cref="ReaderPort"/>, as its USB ID tells (<see cref="ReaderPort.KindOf"/>).</summary>
public enum PortKind
{
    /// <summary>Another USB serial converter: connected only when the user asks.</summary>
    Other,

    /// <summary>An Iron Logic Z-397 Guard converter (USB 0403:1237), a reader wired to it.</summary>
    Z397,

    /// <summary>An Iron Logic Z-2 USB desktop reader (USB 0403:1234), its own converter.</summary>
    Z2Usb,
}
