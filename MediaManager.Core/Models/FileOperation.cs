namespace MediaManager.Core.Models;

public sealed class FileOperation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileId { get; set; } = "";
    public string Operation { get; set; } = "";
    public string OldPath { get; set; } = "";
    public string NewPath { get; set; } = "";
    public DateTime ExecutedAt { get; set; } = DateTime.Now;
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
}
