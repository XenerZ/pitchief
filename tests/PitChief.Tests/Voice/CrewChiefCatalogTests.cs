using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The phrase catalogue read from a CrewChief sound folder (a small copy of its layout in a temp folder).</summary>
public sealed class CrewChiefCatalogTests : IDisposable
{
    private readonly string _voice = Path.Combine(Path.GetTempPath(), "pitchief-cc-voice-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_voice, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Message(string id, params string[] lines)
    {
        var folder = Path.Combine(_voice, id.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(folder);
        if (lines.Length > 0) File.WriteAllLines(Path.Combine(folder, "subtitles.csv"), lines);
    }

    [Fact]
    public void Messages_become_ids_with_their_unique_texts()
    {
        Message("spotter/car_left", "1.wav,\"car left\"", "2.wav,car left", "3.wav,\"left side\"");
        Message("fuel/one_lap_fuel", "1.wav,\"you've only got enough fuel for this lap\"");

        var catalog = CrewChiefCatalog.Read(_voice);

        Assert.Equal(
            [("fuel/one_lap_fuel", "you've only got enough fuel for this lap"), ("spotter/car_left", "car left"), ("spotter/car_left", "left side")],
            catalog);
    }

    [Fact]
    public void Commas_and_quotes_inside_a_text_are_kept()
    {
        Message("flags/yellow_flag", "1.wav,\"yellow flag, stay sharp\"", "2.wav,\"he said \"\"slow\"\"\"");

        Assert.Equal([("flags/yellow_flag", "yellow flag, stay sharp"), ("flags/yellow_flag", "he said \"slow\"")], CrewChiefCatalog.Read(_voice));
    }

    [Fact]
    public void Excluded_categories_and_messages_without_subtitles_are_skipped()
    {
        Message("codriver/left_3", "1.wav,\"left 3\"");
        Message("corners/monza_turn_1", "1.wav,\"turn 1\"");
        Message("spotter_Billy/car_left", "1.wav,\"car left\"");
        Message("flags/virtual_safety_car");
        Message("flags/blue_flag", "1.wav,\"blue flag\"");

        Assert.Equal([("flags/blue_flag", "blue flag")], CrewChiefCatalog.Read(_voice));
    }

    [Fact]
    public void Windows_1252_subtitles_are_read_right()
    {
        // CrewChief saved some files in the Windows code page: 0x92 is a right single quote there.
        Message("acknowledge/not_on_track");
        var bytes = "1.wav,\"You"u8.ToArray().Append((byte)0x92).Concat("re not on track!\""u8.ToArray()).ToArray();
        File.WriteAllBytes(Path.Combine(_voice, "acknowledge", "not_on_track", "subtitles.csv"), bytes);

        Assert.Equal([("acknowledge/not_on_track", "You’re not on track!")], CrewChiefCatalog.Read(_voice));
    }

    [Fact]
    public void Our_phrase_ids_are_crewchief_messages()
    {
        Assert.All(PitChief.Core.Radio.PhraseIds.All, id => Assert.Contains(id.Split('/')[0], CrewChiefCatalog.Categories));
    }
}
