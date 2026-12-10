namespace Gatesmith.Cli;

/// <summary>One field edit from the command line, e.g. <c>--reverse-code on</c>.</summary>
/// <param name="Option">The option name, with its dashes.</param>
/// <param name="Value">The option's value as typed.</param>
public sealed record OptionEdit(string Option, string Value);
