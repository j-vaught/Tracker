using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tracker;

internal static class MetadataRecordPolicy
{
    public static bool KeepLast(string path)
    {
        var root=JsonNode.Parse(File.ReadAllText(path))?.AsObject()??throw new InvalidDataException("Empty metadata.");
        var records=root.FirstOrDefault(pair=>pair.Key.Equals("Records",StringComparison.OrdinalIgnoreCase)).Value as JsonArray
            ??throw new InvalidDataException("Metadata is missing its records array.");
        if(records.Count==0)throw new InvalidDataException("Metadata has no record to retain.");
        bool changed=records.Count>1;var latest=records[^1]?.DeepClone()?.AsObject()??throw new InvalidDataException("Last metadata record is empty.");
        if(changed&&!latest.Any(pair=>pair.Key.Equals("Id",StringComparison.OrdinalIgnoreCase)&&pair.Value is JsonValue value&&value.TryGetValue<string>(out var id)&&!string.IsNullOrWhiteSpace(id)))throw new InvalidDataException("Last metadata record is missing its identity; the original file was kept.");
        if(!changed)return false;
        records.Clear();records.Add(latest);
        var metadata=Library.ValidateMetadata(root.Deserialize<Metadata>(JsonIO.Options)??throw new InvalidDataException("Invalid metadata."),path);
        if(metadata.Records[0].Fields.Any(field=>field==null))throw new InvalidDataException("Last metadata record contains null text fields; the original file was kept.");
        JsonIO.Write(path,root);return true;
    }
}
