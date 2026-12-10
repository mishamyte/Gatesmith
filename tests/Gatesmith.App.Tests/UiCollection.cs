namespace Gatesmith.App.Tests;

/// <summary>Runs its tests one at a time: they share the app, its theme and the localizer.</summary>
[CollectionDefinition(Name)]
public sealed class UiCollection : ICollectionFixture<UiSession>
{
    public const string Name = "Ui";
}
