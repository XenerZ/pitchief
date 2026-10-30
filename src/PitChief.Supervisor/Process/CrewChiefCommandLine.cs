namespace PitChief.Supervisor.Processes;

/// <summary>Builds CrewChief command lines. All argument formatting lives here so the format can change in one place.</summary>
public static class CrewChiefCommandLine
{
    /// <summary>Arguments that start CrewChief for a game with a profile (the profile name without <c>.json</c>).</summary>
    public static string Start(string gameId, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        // CrewChief does not handle escaped quotes in -profile, so such names cannot be passed safely.
        if (profileName.Contains('"'))
            throw new ArgumentException("Profile name must not contain a double quote.", nameof(profileName));

        return $"-game {gameId} -profile \"{profileName}\" -skip_updates";
    }

    /// <summary>Arguments that ask a running CrewChief instance to exit gracefully.</summary>
    public static string Exit() => "-c_exit";
}
