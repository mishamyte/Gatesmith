namespace Gatesmith.App;

/// <summary>
/// Where the user chose to save a file: its local path, or null when the place has none (a document provider that
/// gives no path, or a platform that cannot save files), so Gatesmith cannot write there.
/// </summary>
public sealed record SaveChoice(string? Path);
