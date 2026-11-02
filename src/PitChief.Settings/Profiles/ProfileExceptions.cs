namespace PitChief.Settings.Profiles;

public enum ProfileNameProblem
{
    Empty,
    InvalidCharacters,
    Reserved,
    Duplicate,
}

/// <summary>A profile name that cannot be used (the UI shows a text per <see cref="Problem"/>).</summary>
public sealed class ProfileNameException(string name, ProfileNameProblem problem)
    : ArgumentException($"'{name}' cannot be used as a profile name: {problem}.")
{
    public string Name { get; } = name;

    public ProfileNameProblem Problem { get; } = problem;
}

/// <summary>The profile CrewChief runs on cannot be renamed or deleted.</summary>
public sealed class ProfileInUseException(string name)
    : InvalidOperationException($"Profile '{name}' is in use by the running CrewChief.")
{
    public string Name { get; } = name;
}
