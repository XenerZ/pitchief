using System.Text;
using PitChief.Core.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Sharing a generated voice as an encrypted .pcvoice package and importing it (never with the sample).</summary>
public sealed class VoicePackageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-package-" + Guid.NewGuid().ToString("N"));
    private readonly VoiceLibrary _voices;
    private readonly string _file;

    public VoicePackageTests()
    {
        Directory.CreateDirectory(_root);
        _voices = new VoiceLibrary(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), new ManualTimeProvider(DateTimeOffset.UnixEpoch));
        _file = Path.Combine(_root, "out", "Makłowicz.pcvoice");
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static void Pack(string folder, params string[] ids)
    {
        using var pack = new VoicePackFolder(ids);
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(pack.Path)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
    }

    // A voice with an own phrase in Polish and one in English, and a pack per language.
    private VoiceInfo Voice()
    {
        var sample = Path.Combine(_root, "sample.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        var voice = _voices.Add("Makłowicz", sample, consent: true);
        voice = _voices.SavePhrases(voice.Id, Chattiness.Often,
        [
            new CustomPhrase("", "Rozmaryn.", CustomPhraseKind.Aside, [], "pl", Speed: 1.1, Expression: 0.7),
            new CustomPhrase("", "Rosemary.", CustomPhraseKind.Aside, [], "en"),
        ]);
        Pack(_voices.PackFolder(voice.Id, "pl"), PhraseIds.SpotLeft, "custom/1");
        Pack(_voices.PackFolder(voice.Id, "en"), PhraseIds.SpotLeft, "custom/2");
        return voice;
    }

    private string[] VoiceFolders() => [.. Directory.GetDirectories(_voices.VoicesFolder).Select(Path.GetFileName)!];

    [Fact]
    public void Export_and_import_round_trip_without_the_sample()
    {
        var voice = Voice();

        _voices.ExportPackage(voice.Id, ["pl", "en"], _file);
        var imported = _voices.ImportPackage(_file);

        Assert.NotEqual(voice.Id, imported.Id);
        Assert.Equal("Makłowicz", imported.Name);
        Assert.Equal("", imported.SampleFile);
        Assert.False(imported.CanGenerate);
        Assert.Equal(Chattiness.Often, imported.Chattiness);
        Assert.Equal(("Rozmaryn.", 1.1, 0.7), (imported.CustomPhrases[0].Text, imported.CustomPhrases[0].Speed, imported.CustomPhrases[0].Expression));
        Assert.NotNull(_voices.Find(imported.Id));
        Assert.DoesNotContain(Directory.GetFiles(_voices.VoiceFolder(imported.Id)), f => Path.GetFileName(f).StartsWith("sample", StringComparison.Ordinal));
        foreach (var language in new[] { "pl", "en" })
        {
            var from = _voices.PackFolder(voice.Id, language);
            var to = _voices.PackFolder(imported.Id, language);
            Assert.Equal(Directory.GetFiles(from).Select(Path.GetFileName).Order(), Directory.GetFiles(to).Select(Path.GetFileName).Order());
            foreach (var file in Directory.GetFiles(from)) Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(to, Path.GetFileName(file))));
        }
    }

    private sealed class Steps : IProgress<double>
    {
        public List<double> Seen { get; } = [];

        public void Report(double value) => Seen.Add(value);
    }

    [Fact]
    public void Export_reports_its_progress_up_to_the_end()
    {
        // VM: a 230 MB export showed one unchanging "writing" line for a long time; the user took it for a hang.
        var steps = new Steps();

        _voices.ExportPackage(Voice().Id, ["pl", "en"], _file, steps);

        Assert.True(steps.Seen.Count >= 2);
        Assert.Equal(steps.Seen.Order(), steps.Seen);
        Assert.Equal(1.0, steps.Seen[^1]);
        Assert.True(File.Exists(_file));
    }

    [Fact]
    public void The_package_is_neither_a_zip_nor_readable_text()
    {
        _voices.ExportPackage(Voice().Id, ["pl"], _file);

        var bytes = File.ReadAllBytes(_file);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.False(bytes[0] == 'P' && bytes[1] == 'K');
        Assert.DoesNotContain("Rozmaryn", text, StringComparison.Ordinal);
        Assert.DoesNotContain("phrases", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RIFF", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_chosen_languages_and_their_phrases_are_exported()
    {
        var voice = Voice();

        _voices.ExportPackage(voice.Id, ["pl"], _file);
        var imported = _voices.ImportPackage(_file);

        Assert.True(_voices.HasPack(imported.Id, "pl"));
        Assert.False(Directory.Exists(_voices.PackFolder(imported.Id, "en")));
        Assert.Equal(["Rozmaryn."], imported.CustomPhrases.Select(p => p.Text));
    }

    [Fact]
    public void A_changed_byte_is_refused_and_leaves_nothing_behind()
    {
        _voices.ExportPackage(Voice().Id, ["pl"], _file);
        var before = VoiceFolders();
        var bytes = File.ReadAllBytes(_file);
        bytes[bytes.Length / 2] ^= 0x01;
        File.WriteAllBytes(_file, bytes);

        Assert.Throws<InvalidDataException>(() => _voices.ImportPackage(_file));

        Assert.Equal(before, VoiceFolders());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(5000)]
    public void A_file_that_is_not_a_package_is_refused(int length)
    {
        Voice();
        var before = VoiceFolders();
        File.WriteAllBytes(_file, [.. Enumerable.Range(0, length).Select(i => (byte)(i * 31))]);

        Assert.Throws<InvalidDataException>(() => _voices.ImportPackage(_file));

        Assert.Equal(before, VoiceFolders());
    }

    [Theory]
    [InlineData("../evil.wav")]
    [InlineData("pl/../../evil.wav")]
    [InlineData("pl\\..\\..\\evil.wav")]
    [InlineData("C:/evil.wav")]
    [InlineData("pl/sample.mp3")]
    [InlineData("sample.wav")]
    public void An_entry_outside_the_voice_or_of_another_kind_is_refused(string name)
    {
        VoicePackageFile.Write(_file,
        [
            ("voice.json", new MemoryStream("""{ "name": "Zły" }"""u8.ToArray())),
            ("pl/phrases.json", new MemoryStream("""{ "version": 1, "phrases": [] }"""u8.ToArray())),
            (name, new MemoryStream(VoicePackFolder.SilentWav())),
        ]);

        Assert.Throws<InvalidDataException>(() => _voices.ImportPackage(_file));

        Assert.False(File.Exists(Path.Combine(_voices.VoicesFolder, "evil.wav")));
        Assert.False(File.Exists(Path.Combine(_root, "evil.wav")));
        Assert.Empty(VoiceFolders());
    }

    [Fact]
    public void A_package_without_a_language_is_refused()
    {
        VoicePackageFile.Write(_file, [("voice.json", new MemoryStream("""{ "name": "Pusty" }"""u8.ToArray()))]);

        Assert.Throws<InvalidDataException>(() => _voices.ImportPackage(_file));
        Assert.Empty(VoiceFolders());
    }

    [Fact]
    public void An_imported_voice_keeps_what_its_phrases_say_but_its_chattiness_can_change()
    {
        _voices.ExportPackage(Voice().Id, ["pl"], _file);
        var imported = _voices.ImportPackage(_file);

        Assert.Throws<InvalidOperationException>(() => _voices.SavePhrases(imported.Id, Chattiness.Often, [imported.CustomPhrases[0] with { Text = "Inny." }]));
        Assert.Throws<InvalidOperationException>(() => _voices.SavePhrases(imported.Id, Chattiness.Often, []));
        Assert.Equal(Chattiness.Rarely, _voices.SavePhrases(imported.Id, Chattiness.Rarely, imported.CustomPhrases).Chattiness);
        Assert.True(File.Exists(Path.Combine(_voices.PackFolder(imported.Id, "pl"), "custom__1__1.wav")));
    }

    [Fact]
    public void The_built_in_voice_cannot_be_exported()
    {
        Assert.Throws<InvalidOperationException>(() => _voices.ExportPackage(VoiceInfo.BuiltInId, ["pl"], _file));
    }
}
