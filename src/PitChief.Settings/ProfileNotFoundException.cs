namespace PitChief.Settings;

/// <summary>Thrown when a CrewChief profile file does not exist (e.g. deleted in CrewChief's own window).</summary>
public sealed class ProfileNotFoundException : FileNotFoundException
{
    public ProfileNotFoundException(string name, string path, Exception? inner = null)
        : base($"Profile '{name}' does not exist.", path, inner)
    {
        Name = name;
    }

    public string Name { get; }
}
