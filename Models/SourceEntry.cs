namespace WPFWebApp.Models;

/// <summary>One address on the Source screen. One that is switched off is kept but not used.</summary>
public sealed class SourceEntry
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
}
