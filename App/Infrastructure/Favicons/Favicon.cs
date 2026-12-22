namespace App.Infrastructure.Favicons;

// A stored image is answered from its file: a response body is text
public sealed record Favicon(string Type, string? File = null, string? Text = null);
