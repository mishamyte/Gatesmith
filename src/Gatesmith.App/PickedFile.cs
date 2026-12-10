namespace Gatesmith.App;

/// <summary>A file the user picked, read whole.</summary>
/// <param name="Name">Its name, without the folder.</param>
/// <param name="Bytes">What it holds.</param>
public sealed record PickedFile(string Name, byte[] Bytes)
{
    public string Name { get; } = Name;

    public byte[] Bytes { get; } = Bytes;
}
