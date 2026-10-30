namespace PitChief.Settings;

/// <summary>Thrown when a CrewChief profile file cannot be parsed as a JSON object.</summary>
public sealed class ProfileCorruptException : Exception
{
    public ProfileCorruptException(string name, string path, Exception inner)
        : base($"Profile '{name}' at '{path}' is not valid: {inner.Message}", inner)
    {
        Name = name;
        Path = path;
    }

    public string Name { get; }

    public string Path { get; }
}
