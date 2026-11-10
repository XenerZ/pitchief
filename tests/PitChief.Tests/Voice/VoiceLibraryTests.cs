using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

public sealed class VoiceLibraryTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-voices-" + Guid.NewGuid().ToString("N"));
    private readonly string _sample;

    public VoiceLibraryTests()
    {
        Directory.CreateDirectory(_root);
        _sample = Path.Combine(_root, "mój głos.wav");
        File.WriteAllBytes(_sample, VoicePackFolder.SilentWav());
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

    private VoiceLibrary Library() => new(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), new ManualTimeProvider(At));

    [Fact]
    public void Built_in_voice_is_always_first()
    {
        var list = Library().List();

        var builtIn = Assert.Single(list);
        Assert.Equal(VoiceInfo.BuiltInId, builtIn.Id);
        Assert.Equal("Piper mc_speech", builtIn.Name);
        Assert.Equal(Path.Combine(_root, "app-voice", "pl"), Library().PackFolder(VoiceInfo.BuiltInId, "pl"));
    }

    [Fact]
    public void Adding_copies_the_sample_and_writes_voice_json()
    {
        var library = Library();
        var changed = 0;
        library.Changed += () => changed++;

        var voice = library.Add("Ja", _sample, consent: true);

        var folder = Path.Combine(_root, "voices", voice.Id);
        Assert.True(File.Exists(Path.Combine(folder, "sample.wav")));
        Assert.True(File.Exists(Path.Combine(folder, "voice.json")));
        Assert.Equal(At, voice.Created);
        Assert.True(voice.Consent);
        Assert.Equal("chatterbox", voice.Engine);
        Assert.Equal(["builtin", voice.Id], Library().List().Select(v => v.Id));
        Assert.Equal(Path.Combine(folder, "pl"), library.PackFolder(voice.Id, "pl"));
        Assert.False(library.HasPack(voice.Id, "pl"));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Consent_is_required()
    {
        Assert.Throws<ArgumentException>(() => Library().Add("Ja", _sample, consent: false));
        Assert.False(Directory.Exists(Path.Combine(_root, "voices")) && Directory.EnumerateDirectories(Path.Combine(_root, "voices")).Any());
    }

    [Fact]
    public void Only_wav_or_mp3_samples_that_exist()
    {
        var ogg = Path.Combine(_root, "x.ogg");
        File.WriteAllBytes(ogg, [1]);

        Assert.Throws<ArgumentException>(() => Library().Add("Ja", ogg, consent: true));
        Assert.Throws<ArgumentException>(() => Library().Add("Ja", Path.Combine(_root, "missing.wav"), consent: true));
        Assert.Throws<ArgumentException>(() => Library().Add("  ", _sample, consent: true));
    }

    [Fact]
    public void Polish_names_give_ascii_ids()
    {
        var voice = Library().Add("Głos ligowy Żółć", _sample, consent: true);

        Assert.StartsWith("glos-ligowy-zolc-", voice.Id, StringComparison.Ordinal);
        Assert.Equal("Głos ligowy Żółć", voice.Name);
    }

    [Fact]
    public void Deleting_removes_the_folder()
    {
        var library = Library();
        var voice = library.Add("Ja", _sample, consent: true);

        library.Delete(voice.Id);

        Assert.False(Directory.Exists(Path.Combine(_root, "voices", voice.Id)));
        Assert.Single(library.List());
    }

    [Fact]
    public void The_built_in_voice_cannot_be_deleted()
    {
        Assert.Throws<InvalidOperationException>(() => Library().Delete(VoiceInfo.BuiltInId));
    }

    [Fact]
    public void A_broken_voice_json_is_skipped_not_thrown()
    {
        var broken = Path.Combine(_root, "voices", "broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "voice.json"), "{ nope");

        Assert.Single(Library().List());
    }

    [Fact]
    public void The_active_voice_is_saved_with_the_settings()
    {
        var store = new PitChief.Core.AppSettingsStore(Path.Combine(_root, "settings.json"));
        var settings = new PitChief.Core.AppSettings { ActiveVoice = "ja-1a2b" };

        store.Save(settings);

        Assert.Equal("ja-1a2b", store.Load().ActiveVoice);
        Assert.Equal(settings, store.Load());
        Assert.NotEqual(settings, settings with { ActiveVoice = null });
    }

    [Fact]
    public void Local_folders_live_under_local_app_data()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.Equal(Path.Combine(local, "PitChief"), PitChief.Core.AppPaths.LocalFolder);
        Assert.Equal(Path.Combine(local, "PitChief", "voicegen"), PitChief.Core.AppPaths.VoiceGenFolder);
        Assert.Equal(Path.Combine(local, "PitChief", "voices"), PitChief.Core.AppPaths.VoicesFolder);
    }

    [Fact]
    public void A_pack_with_a_manifest_counts_as_present()
    {
        var library = Library();
        var voice = library.Add("Ja", _sample, consent: true);
        Directory.CreateDirectory(library.PackFolder(voice.Id, "pl"));
        File.WriteAllText(Path.Combine(library.PackFolder(voice.Id, "pl"), PhrasePack.ManifestFile), "{}");

        Assert.True(library.HasPack(voice.Id, "pl"));
    }
}
