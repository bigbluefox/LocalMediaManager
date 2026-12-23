namespace MediaManager.Core.Models;

public sealed class ArchiveFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
