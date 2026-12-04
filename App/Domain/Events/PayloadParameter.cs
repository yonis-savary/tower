namespace App.Domain.Events;

// `Default` is its text, null when a value must be given
public sealed record PayloadParameter(string Name, string? Default);
