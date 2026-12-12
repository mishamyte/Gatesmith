namespace Gatesmith.App;

/// <summary>
/// What a phone shows while a firmware update runs (<see cref="IPlatform.ShowUpdate"/>): a notification with a
/// <see cref="Title"/>, a line of <see cref="Text"/> and how far the update is, under <see cref="Channel"/>, the name
/// Android's settings list such notifications by.
/// </summary>
public sealed record UpdateNotice(string Channel, string Title, string Text, int Percent);
