namespace PitChief.Core;

/// <summary>
/// Whether Assetto Corsa's CrewChiefEx Python app is on: SimHub takes AC's opponents from it (SimHub wiki; step 0 D3),
/// so without it the field is empty in AC.
/// </summary>
public static class AcCrewChiefExCheck
{
    /// <summary>True: <c>[CREWCHIEFEX]</c> has <c>ACTIVE=1</c>; false: the section is missing or inactive; null: no file.</summary>
    public static bool? IsActive(string pythonIniPath)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(pythonIniPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var inSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inSection = string.Equals(line, "[CREWCHIEFEX]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection) continue;
            var parts = line.Split('=', 2);
            if (parts.Length == 2 && string.Equals(parts[0].Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase))
                return parts[1].Trim() == "1";
        }

        return false;
    }

    /// <summary><c>Documents\Assetto Corsa\cfg\python.ini</c>.</summary>
    public static string DefaultPythonIni()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Assetto Corsa", "cfg", "python.ini");
}
