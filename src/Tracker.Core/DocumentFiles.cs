namespace Tracker;

internal static class DocumentFiles
{
    internal static bool IsMetadataPath(string path)=>path.EndsWith(".tracker.json",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".tracker.json.bak",StringComparison.OrdinalIgnoreCase);
    internal static void RequireAttachment(string path)
    {
        if(IsMetadataPath(path))throw new InvalidDataException("Tracker's JSON metadata files cannot be added as attachments.");
    }
}
