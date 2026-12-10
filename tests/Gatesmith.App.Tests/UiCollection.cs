namespace Gatesmith.App.Tests;

/// <summary>
/// Runs its tests one at a time: they share the session's UI thread and the static localizer (each gets its own app).
/// </summary>
[CollectionDefinition(Name)]
public sealed class UiCollection : ICollectionFixture<UiSession>
{
    public const string Name = "Ui";
}
