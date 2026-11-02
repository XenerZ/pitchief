using System.Text.Json.Nodes;
using PitChief.Settings.Schema;

// SchemaGen <exe.config> <profile.json> <output.json> [<overrides.json>]
// Writes the generated schema; prints game prefixes it does not know and keys without overrides. Never writes the overrides.
if (args.Length is < 3 or > 4)
{
    Console.Error.WriteLine("Usage: SchemaGen <CrewChiefV4.exe.config> <profile.json> <output.json> [<overrides.json>]");
    return 2;
}

var json = SchemaGenerator.Generate(args[0], args[1]);
File.WriteAllText(args[2], json);

var keys = ExeConfigReader.ReadDefaults(args[0]).Keys.ToList();
Console.WriteLine($"{keys.Count} settings written to {args[2]}");

var unknown = SchemaGenerator.UnknownPrefixes(keys);
Console.WriteLine($"Key prefixes not mapped to a game (>= 3 keys): {string.Join(", ", unknown)}");

if (args.Length == 4 && File.Exists(args[3]))
{
    var overrides = JsonNode.Parse(File.ReadAllText(args[3]))?["settings"] as JsonObject ?? [];
    var missing = keys.Where(k => !overrides.ContainsKey(k)).ToList();
    Console.WriteLine($"Keys without overrides: {missing.Count}");
    foreach (var key in missing) Console.WriteLine("  " + key);
}

return 0;
