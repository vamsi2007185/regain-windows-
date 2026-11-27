namespace Regain.Core.Models;

public sealed class FocusActivity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#7C6BFF";
    public string IconGlyph { get; set; } = "★";
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public override string ToString() => Name;
}
