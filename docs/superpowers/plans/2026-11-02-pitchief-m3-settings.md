# PitChief M3 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ekran Ustawienia: wszystkie ustawienia CrewChief (PL/EN) w grupach, profile, pełne przypisywanie przycisków i „Zastosuj” z bezpiecznym restartem CrewChief; do tego ustawienia samego PitChief.

**Architecture:** `PitChief.Settings` dostaje schemat (wygenerowany z `CrewChiefV4.exe.config` i profilu + ręczne dopiski PL/EN), katalog ustawień, szkic zmian, menedżer profili, magazyn `ControllerData` i maszynę stanów `ApplyCoordinator` (za interfejsami do supervisora i stanu jazdy). Nasłuch przycisków DirectInput żyje w Host za interfejsem z Core. UI dostaje stronę `/settings` i pasek „Oczekujące zmiany”.

**Tech Stack:** .NET 10, Blazor (BlazorWebView), System.Text.Json (`JsonNode`), Vortice.DirectInput (Host), xUnit + bUnit.

**Spec:** `docs/superpowers/specs/2026-11-02-pitchief-m3-settings-design.md` (uzupełnia `docs/superpowers/specs/2026-10-30-pitchief-design.md` §6.3)

## Global Constraints

- `net10.0-windows` (Host: `net10.0-windows10.0.17763.0`), `Nullable` enable, `TreatWarningsAsErrors` true.
- `PitChief.Settings` zależy tylko od `PitChief.Core`. Supervisor, Bridge i UI nie są jego zależnościami — dostęp przez interfejsy zdefiniowane w Settings, adaptery w UI.
- DirectInput tylko w `PitChief.Host`; interfejs `IButtonListener` w `PitChief.Core`.
- Kompozycja wyłącznie w `src/PitChief.Host/CompositionRoot.cs` (i lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- PitChief nigdy nie traci ustawień CrewChief: każdy zapis profilu i `ControllerData` robi kopię do `backups\` (10 ostatnich na plik), zapis atomowy (`AtomicFile`), zapis profilu tylko kluczy ze szkicu na świeżym odczycie z dysku.
- Zapis profilu działającego CrewChief wyłącznie po jego zatrzymaniu (M0/E7).
- Liczby z `exe.config` i schematu parsowane `CultureInfo.InvariantCulture`; typ ustawienia ze schematu, nie z wyglądu wartości.
- Oczekiwanie „w boksie”: stosowanie przy `InPitlane == true` albo braku telemetrii > 10 s.
- Okno „naciśnij przycisk”: limit 10 s, Esc anuluje. Klawiatura: `guid 6f1d2b61-d5a0-11cf-bfc7-444553540000`, `deviceType 19`, `buttonIndex` = kod klawisza DirectInput (`DIK_*`; w danych M0 `47` = V).
- Port MQTT 1024–65535.
- Testy nie dotykają prawdziwych `Documents`, `%APPDATA%`, menu Start ani instalacji CrewChief — tylko kopie w `tests/PitChief.Tests/Fixtures` i katalogi tymczasowe.
- UI: Liquid Glass wg `docs/superpowers/design/2026-10-31-liquid-glass-mockup.html`, `wwwroot/glass.css`, `app.css`; teksty PL + EN w `Resources/Strings*.resx`; testy UI w kolekcji `"UI"`.
- `git add` z jawnymi ścieżkami; nigdy nie commitujemy `spikes/` ani `.superpowers/`.

## Review Focus

1. **CrewChief działa na innym profilu niż edytowany** — „Zastosuj” zapisuje od razu, bez restartu i bez pytania o tor; test w Task 6.
2. **Profil zmieniony z zewnątrz w trakcie edycji** (okno CrewChief, kroki startu) — zapis zmienia tylko klucze szkicu, cudze zmiany zostają; test w Task 6.
3. **„Zastosuj” w stanie Starting / Restarting / Hung CrewChief** — przycisk zablokowany z podpowiedzią, oczekujące zmiany czekają na Running albo Stopped; test w Task 6.
4. **Ustawienie float z domyślną wartością wyglądającą jak int** (`"5"`) i polski przecinek — wartość zapisana jako liczba zmiennoprzecinkowa, pole akceptuje `0,5` i `0.5`; test w Task 4.
5. **Zmiana nazwy albo usunięcie profilu, który jest `LastProfile` lub domyślnym dla gry** — `AppSettings` poprawione (nowa nazwa / usunięty wpis); test w Task 3.

---

## Struktura plików

```
src/PitChief.Settings/
  Schema/SettingType.cs, SettingLevel.cs, LocalizedText.cs, SettingDefinition.cs, SettingGroups.cs,
         GameKeyPrefixes.cs, ExeConfigReader.cs, SchemaCatalog.cs, SettingValues.cs
  Schema/settings-schema.generated.json, settings-schema.overrides.json   (EmbeddedResource)
  Draft/SettingsDraft.cs, ValidationResult.cs
  Profiles/ProfileManager.cs, ProfileNameException.cs, ProfileInUseException.cs
  Controllers/ControllerDataStore.cs, ControllerDataFile.cs, ControllerBindings.cs
  Apply/ApplyCoordinator.cs, ApplyState.cs, ICrewChiefControl.cs, IDrivingStatus.cs
src/PitChief.Core/Input/IButtonListener.cs, ButtonPress.cs, InputDevice.cs
src/PitChief.Host/Input/DirectInputButtonListener.cs
src/PitChief.UI/SettingsSession.cs, SupervisorCrewChiefControl.cs, RaceDrivingStatus.cs
src/PitChief.UI/Pages/SettingsPage.razor
src/PitChief.UI/Components/SettingRow.razor, PendingChangesBar.razor, ApplyWhenDialog.razor, ProfileMenu.razor,
                           BindingsSection.razor, ButtonCaptureDialog.razor, PitChiefSection.razor
tools/SchemaGen/SchemaGen.csproj, Program.cs
tests/PitChief.Tests/Settings/*Tests.cs ; tests/PitChief.Tests/UI/SettingsPageTests.cs
tests/PitChief.Tests/Fixtures/CrewChief/CrewChiefV4.exe.config
tests/PitChief.Tests/Fixtures/Profiles/Assetto.json, LMU.json, ControllerData/{Assetto,LMU,defaultSettings,PitChief-Spike}.json
```

---

### Task 1: Dane testowe, odczyt `exe.config`, generator i katalog schematu

**Files:**
- Create: fixtures (kopie, bajt w bajt): `E:\GRY\CrewChief\CrewChiefV4.exe.config` → `tests/PitChief.Tests/Fixtures/CrewChief/CrewChiefV4.exe.config`; `Documents\CrewChiefV4\Profiles\Assetto.json`, `LMU.json` → `Fixtures/Profiles/`; `Profiles\ControllerData\*.json` → `Fixtures/Profiles/ControllerData/` (kopiowane do katalogu wyjściowego testów jak istniejące fixtures)
- Create: `src/PitChief.Settings/Schema/SettingType.cs`, `SettingLevel.cs`, `LocalizedText.cs`, `SettingDefinition.cs`, `SettingGroups.cs`, `GameKeyPrefixes.cs`, `ExeConfigReader.cs`, `SettingValues.cs`, `SchemaCatalog.cs`
- Create: `tools/SchemaGen/SchemaGen.csproj`, `tools/SchemaGen/Program.cs`; Modify: `PitChief.sln`
- Create: `src/PitChief.Settings/Schema/settings-schema.generated.json` (wynik generatora), `settings-schema.overrides.json` (na razie `{ "settings": {}, "actions": {} }`); Modify: `PitChief.Settings.csproj` (EmbeddedResource)
- Test: `tests/PitChief.Tests/Settings/ExeConfigReaderTests.cs`, `SchemaGenTests.cs`, `SchemaCatalogTests.cs`

**Interfaces:**
- Produces:
  - `enum SettingType { Bool, Int, Float, String, Enum, Path }`, `enum SettingLevel { Core, Advanced }`
  - `sealed record LocalizedText(string En, string? Pl) { string Get(CultureInfo culture); }` — `Pl` gdy kultura `pl` i niepuste, inaczej `En`
  - `sealed record SettingOption(string Value, LocalizedText Label)`
  - `sealed record SettingDefinition(string Key, SettingType Type, JsonNode? Default, string Group, IReadOnlyList<string> Games, SettingLevel Level, LocalizedText Label, LocalizedText Description, IReadOnlyList<SettingOption> Options, double? Min, double? Max, double? Step, bool Managed, bool Unknown) { bool AppliesTo(string? gameId); }` — `Games` puste = wszystkie gry; `AppliesTo(null)` = true
  - `static class SettingGroups { IReadOnlyList<string> Ordered; const string New = "new"; }` — identyfikatory w kolejności specu: `general, audio, spotter, messages, fuel, tyres, flags, pit, speech, controls, games, overlay, advanced, new`; etykiety w `.resx` UI jako `SettingsGroup_<id>`
  - `static class GameKeyPrefixes { IReadOnlyList<string> GamesFor(string key); }` — gry `GameCatalog` z prefiksu klucza, pusta lista = wszystkie
  - `static class ExeConfigReader { IReadOnlyDictionary<string, string> ReadDefaults(string exeConfigPath); }` — `<setting name>` → surowe `<value>`; brak pliku → `FileNotFoundException`
  - `static class SettingValues { JsonNode? FromRaw(string raw, SettingType type); SettingType InferType(string key, string raw); }`
  - `sealed class SchemaCatalog { static SchemaCatalog LoadEmbedded(); static SchemaCatalog FromJson(string generated, string overrides); IReadOnlyList<SettingDefinition> Definitions; SettingDefinition? Find(string key); IReadOnlyList<SettingDefinition> ForProfile(JsonObject userSettings); SchemaCatalog WithInstallDefaults(IReadOnlyDictionary<string,string> defaults); LocalizedText ActionLabel(string action); }`

- [ ] **Step 1: Copy the fixtures** (bez zmian w treści; sprawdź `git diff --stat` = tylko nowe pliki).
- [ ] **Step 2: Write failing tests**

```csharp
[Fact] public void Reads_all_558_settings_with_raw_values()
{
    var d = ExeConfigReader.ReadDefaults(Fixture("CrewChief/CrewChiefV4.exe.config"));
    Assert.Equal(558, d.Count);
    Assert.Equal("NEVER", d["tts_setting_listprop"]);
}

[Theory]
[InlineData("enable_shared_memory", "True", SettingType.Bool)]
[InlineData("acc_udp_data_port", "9000", SettingType.Int)]
[InlineData("acc_spotter_car_length", "5.0", SettingType.Float)]
[InlineData("tts_setting_listprop", "NEVER", SettingType.Enum)]
[InlineData("acs_install_path", "x", SettingType.Path)]
[InlineData("acc_launch_exe", "x", SettingType.Path)]
[InlineData("acc_launch_params", "-applaunch 805550", SettingType.String)]
public void Infers_type(string key, string raw, SettingType expected) => Assert.Equal(expected, SettingValues.InferType(key, raw));

[Fact] public void Float_default_stays_float_and_parses_invariant()
    => Assert.Equal(0.5, SettingValues.FromRaw("0.5", SettingType.Float)!.GetValue<double>());

[Theory]
[InlineData("acc_udp_data_port", "ACC")]
[InlineData("rf2_enable_auto_fuel", "RF2")]
[InlineData("lmu_enable_auto_fuel", "LMU")]
public void Game_prefix_maps_to_catalog_game(string key, string game) => Assert.Contains(game, GameKeyPrefixes.GamesFor(key));

[Fact] public void Key_without_game_prefix_applies_to_all_games() => Assert.Empty(GameKeyPrefixes.GamesFor("enable_shared_memory"));

[Fact] public void Generator_takes_types_and_defaults_from_config_and_english_descriptions_from_profile()
{
    var json = SchemaGenerator.Generate(Fixture("CrewChief/CrewChiefV4.exe.config"), Fixture("Profiles/Assetto.json"));
    var root = JsonNode.Parse(json)!.AsObject()["settings"]!.AsObject();
    Assert.Equal(558, root.Count);
    Assert.Equal("int", (string)root["acc_udp_data_port"]!["type"]!);
    Assert.StartsWith("ACC network data UDP port", (string)root["acc_udp_data_port"]!["descriptionEn"]!);
}

[Fact] public void Unknown_profile_key_lands_in_new_group_typed_by_json_value()
{
    var catalog = SchemaCatalog.FromJson(MinimalGenerated, """{ "settings": {}, "actions": {} }""");
    var defs = catalog.ForProfile(JsonNode.Parse("""{ "brand_new_key": 3, "#brand_new_key": "New thing" }""")!.AsObject());
    var d = Assert.Single(defs, x => x.Key == "brand_new_key");
    Assert.True(d.Unknown); Assert.Equal(SettingGroups.New, d.Group); Assert.Equal(SettingType.Int, d.Type);
    Assert.Equal("New thing", d.Description.En);
    Assert.DoesNotContain(defs, x => x.Key.StartsWith('#'));
}

[Fact] public void Overrides_win_over_generated_values_and_missing_label_comes_from_key()
{
    var catalog = SchemaCatalog.FromJson(MinimalGenerated, """{ "settings": { "tts_setting_listprop": { "group": "audio", "level": "core", "labelPl": "Synteza mowy" } }, "actions": {} }""");
    var d = catalog.Find("tts_setting_listprop")!;
    Assert.Equal("audio", d.Group); Assert.Equal(SettingLevel.Core, d.Level);
    Assert.Equal("Synteza mowy", d.Label.Get(CultureInfo.GetCultureInfo("pl")));
    Assert.Equal("Tts setting", d.Label.En);
}

[Fact] public void Install_defaults_replace_schema_defaults()
    => Assert.Equal("ALWAYS", (string)SchemaCatalog.FromJson(MinimalGenerated, EmptyOverrides)
        .WithInstallDefaults(new Dictionary<string, string> { ["tts_setting_listprop"] = "ALWAYS" })
        .Find("tts_setting_listprop")!.Default!);
```

(`Fixture(...)` — helper ścieżki do skopiowanych fixtures; `MinimalGenerated` — mały ręczny JSON z 2–3 kluczami w formacie generatora.)

- [ ] **Step 3: Run tests, expect FAIL (types missing).** `dotnet test tests/PitChief.Tests --filter "FullyQualifiedName~PitChief.Tests.Settings"`
- [ ] **Step 4: Implement.**
  - `SettingValues.InferType`: `True`/`False` → Bool; klucz kończy się `_listprop` → Enum; `_path`, `_exe`, `_folder` → Path; liczba całkowita → Int; liczba z `.` → Float; reszta → String.
  - `GameKeyPrefixes`: tabela prefiks → id gier `GameCatalog`, punkt wyjścia: `acc_`→ACC; `ace_`→ASSETTO_EVO; `acs_`, `ac_`→ASSETTO_64BIT, ASSETTO_32BIT, ASSETTO_128CARS, ASSETTO_PRO, ASSETTO_64BIT_RALLY; `ams_`→AMS; `ams2_`→AMS2, AMS2_NETWORK; `pcars_`→PCARS_64BIT, PCARS_32BIT, PCARS_NETWORK; `pcars2_`→PCARS2, PCARS2_NETWORK; `rf1_`→RF1, GSC, MARCAS, FTRUCK, ASR; `rf2_`→RF2; `lmu_`→LMU; `iracing_`→IRACING; `r3e_`→RACE_ROOM; `f1_`→wszystkie F1_*; `gtr2_`→GTR2; `rbr_`→RBR; `dirt_`→DIRT, DIRT_2; `pmr_`→PMR. Generator wypisuje na stdout pierwsze segmenty kluczy (do `_`) występujące ≥ 3 razy, których tabela nie zna — sprawdź tę listę na prawdziwym pliku i uzupełnij tabelę o prefiksy gier, które się w niej pojawią.
  - Format `settings-schema.generated.json`: `{ "settings": { "<key>": { "type": "int", "default": <JSON>, "games": [..], "descriptionEn": ".." } } }`, klucze posortowane ordinal.
  - Format `settings-schema.overrides.json`: `{ "settings": { "<key>": { "group", "level", "labelEn", "labelPl", "descriptionPl", "type", "options": [{ "value", "en", "pl" }], "min", "max", "step", "managed" } }, "actions": { "<action>": { "en", "pl" } } }` — wszystkie pola opcjonalne. Brak `group` → `advanced`; brak `level` → `advanced`.
  - Etykieta z klucza: bez sufiksu `_listprop`, `_` → spacje, pierwsza litera wielka.
  - `SchemaGenerator` (w `tools/SchemaGen`, klasa publiczna testowana przez referencję projektu testów do SchemaGen): `string Generate(string exeConfigPath, string profilePath)`. `Program.cs`: `SchemaGen <exe.config> <profile.json> <output.json> [<overrides.json>]` — zapisuje wyjście, wypisuje nieznane prefiksy i klucze bez wpisu w dopiskach. Nigdy nie zapisuje pliku dopisków.
- [ ] **Step 5: Run the generator on the fixtures** → `src/PitChief.Settings/Schema/settings-schema.generated.json`; zapisz jego wyjście (nieznane prefiksy) w raporcie.
- [ ] **Step 6: Run tests, expect PASS; full suite green.**
- [ ] **Step 7: Commit** `feat: settings schema generator and catalog`

---

### Task 2: Dopiski schematu — grupy, core, PL/EN, opcje list, zakresy, klucze zarządzane

**Files:**
- Modify: `src/PitChief.Settings/Schema/settings-schema.overrides.json`
- Modify: `src/PitChief.Supervisor/ProfileLaunchStep.cs`, `src/PitChief.Bridge/Config/BridgeLaunchStep.cs` (publiczna lista kluczy)
- Test: `tests/PitChief.Tests/Settings/SchemaContentTests.cs`

**Interfaces:**
- Consumes: format dopisków z Task 1, `SchemaCatalog.LoadEmbedded()`.
- Produces: `ProfileLaunchStep.ManagedKeys` i `BridgeLaunchStep.ManagedKeys` (`public static IReadOnlyCollection<string>`), używane przez krok startu i test.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Every_known_key_has_a_real_group_and_both_labels()
{
    var catalog = SchemaCatalog.LoadEmbedded();
    Assert.All(catalog.Definitions, d =>
    {
        Assert.Contains(d.Group, SettingGroups.Ordered);
        Assert.NotEqual(SettingGroups.New, d.Group);
        Assert.False(string.IsNullOrWhiteSpace(d.Label.Pl), d.Key);
        Assert.False(string.IsNullOrWhiteSpace(d.Label.En), d.Key);
    });
}

[Fact] public void Every_described_key_has_a_polish_description()
    => Assert.All(SchemaCatalog.LoadEmbedded().Definitions.Where(d => d.Description.En.Length > 0),
        d => Assert.False(string.IsNullOrWhiteSpace(d.Description.Pl), d.Key));

[Fact] public void Every_enum_has_options_containing_its_default()
    => Assert.All(SchemaCatalog.LoadEmbedded().Definitions.Where(d => d.Type == SettingType.Enum), d =>
    {
        Assert.NotEmpty(d.Options);
        Assert.Contains(d.Options, o => o.Value == (string)d.Default!);
    });

[Fact] public void Managed_keys_are_exactly_the_launch_step_keys()
    => Assert.Equal(
        ProfileLaunchStep.ManagedKeys.Concat(BridgeLaunchStep.ManagedKeys).Order(),
        SchemaCatalog.LoadEmbedded().Definitions.Where(d => d.Managed).Select(d => d.Key).Order());

[Fact] public void Every_controller_action_has_labels()
{
    var actions = ControllerActionsFromFixtures(); // akcje z Fixtures/Profiles/ControllerData/*.json
    var catalog = SchemaCatalog.LoadEmbedded();
    Assert.All(actions, a => Assert.NotEqual(a, catalog.ActionLabel(a).Pl));
}

[Fact] public void Core_level_is_a_small_curated_set() // użytkownik widzi najpierw to, co ważne
{
    var core = SchemaCatalog.LoadEmbedded().Definitions.Count(d => d.Level == SettingLevel.Core);
    Assert.InRange(core, 40, 150);
}
```

- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Fill the overrides** for all 558 keys and all controller actions:
  - `group` z listy `SettingGroups.Ordered` (bez `new`), według znaczenia klucza i opisu EN; klucze konkretnej gry (prefiks) → `games`, chyba że dotyczą np. spottera tej gry (wtedy `spotter`).
  - `level: "core"` dla ustawień, które kierowca zmienia na co dzień (głośności, urządzenia dźwięku, TTS, spotter wł./wył. i odległości, częstotliwość komunikatów, paliwo i strategia, rozpoznawanie mowy, ścieżki instalacji gier).
  - `labelEn` krótkie (≤ 6 słów), `labelPl` i `descriptionPl` — tłumaczenie znaczenia opisu EN (naturalny polski, bez kalek; terminologia wyścigowa: „spotter”, „boks”, „pit-stop”, „okrążenie”).
  - `options` dla każdego `Enum`: wartości ustalone z opisu `#klucz` w profilu i z wartości domyślnej (`tts_setting_listprop`: `NEVER`, `ONLY_WHEN_NECESSARY`, `ALWAYS` — sprawdź w opisie i dopisz brakujące). Gdy opis nie wymienia wartości, a wartość jest znana tylko z domyślnej: zmień `type` na `string` i zapisz klucz w raporcie.
  - `min`/`max`/`step` dla liczb, gdy opis albo sens je wyznacza (głośność 0–1 krok 0,05, porty 1024–65535, procenty 0–100).
  - `managed: true` dla `run_immediately`, `minimize_on_startup`, `minimize_to_tray`, `enable_mqtt_telemetry`, `enable_shared_memory`, `mqtt_topic_drivername`, `update_interval`.
  - Sekcja `actions`: PL/EN dla każdej akcji z `buttonAssignments` fixtures.
- [ ] **Step 4: Expose `ManagedKeys`** w obu krokach startu i użyj ich w istniejących słownikach (bez zmiany zachowania; istniejące testy kroków przechodzą).
- [ ] **Step 5: Run tests, expect PASS; full suite green.**
- [ ] **Step 6: Commit** `feat: Polish and English texts, groups and ranges for every CrewChief setting`

---

### Task 3: Operacje na profilach i domyślny profil dla gry

**Files:**
- Modify: `src/PitChief.Settings/ProfileStore.cs` — `WriteOverrides`, `Delete`, `Rename`, `RestoreBackup`
- Create: `src/PitChief.Settings/Profiles/ProfileManager.cs`, `ProfileNameException.cs`, `ProfileInUseException.cs`
- Modify: `src/PitChief.Core/AppSettings.cs` — `DefaultProfiles`
- Test: `tests/PitChief.Tests/Settings/ProfileStoreTests.cs` (dopisane), `ProfileManagerTests.cs`

**Interfaces:**
- Produces:
  - `ProfileStore.WriteOverrides(string name, IReadOnlyDictionary<string, JsonNode?> overrides) -> string?` — jak `ApplyOverrides`, zwraca ścieżkę kopii zapasowej zrobionej przed zapisem (null: nic nie zmieniono); `ApplyOverrides` deleguje do niego
  - `ProfileStore.Delete(string name)` (kopia, potem usunięcie), `ProfileStore.Rename(string from, string to)` (kopia źródła; cel nie może istnieć), `ProfileStore.RestoreBackup(string name, string backupPath) -> string?` (kopia bieżącego, potem przywrócenie; zwraca ścieżkę nowej kopii), `ProfileStore.LatestBackup(string name) -> string?` (najnowsza kopia albo null)
  - `ProfileManager(ProfileStore profiles, ControllerDataStore controllers, AppSettingsStore settings, Func<string?> runningProfile)`: `IReadOnlyList<string> List()`, `Create(string name, string? copyFrom)` (`copyFrom` null → kopia `defaultSettings`), `Duplicate(string name, string newName)`, `Rename(string name, string newName)`, `Delete(string name)`, `SetDefault(string gameId, string? name)`, `string? DefaultFor(string gameId)`
  - `ProfileNameException(string name, string reason)`, `ProfileInUseException(string name)`
  - `AppSettings.DefaultProfiles : IReadOnlyDictionary<string, string>` (gameId → profil, domyślnie pusty)
- Consumes: `ControllerDataStore` z Task 5 — **w tym tasku** użyj tylko jego operacji plikowych `Exists/Copy/Rename/Delete(string profile)`; zdefiniuj `ControllerDataStore` z tymi czterema metodami tutaj (plik `src/PitChief.Settings/Controllers/ControllerDataStore.cs`, konstruktor `(string controllerDataFolder, string backupsFolder, IClock clock)`, kopie w `backups\controllerdata\<profil>`), Task 5 dopisze odczyt i zapis.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Rename_moves_profile_and_controller_data_and_updates_app_settings()
{
    Seed("Liga"); SeedControllerData("Liga");
    Settings.Save(new AppSettings { LastProfile = "Liga", DefaultProfiles = new Dictionary<string, string> { ["ACC"] = "Liga" } });
    Manager.Rename("Liga", "Liga 2026");
    Assert.True(Profiles.Exists("Liga 2026")); Assert.False(Profiles.Exists("Liga"));
    Assert.True(Controllers.Exists("Liga 2026"));
    var s = Settings.Load();
    Assert.Equal("Liga 2026", s.LastProfile); Assert.Equal("Liga 2026", s.DefaultProfiles["ACC"]);
}

[Fact] public void Delete_backs_up_and_clears_settings_references()
{
    Seed("Liga"); Settings.Save(new AppSettings { LastProfile = "Liga", DefaultProfiles = new Dictionary<string, string> { ["ACC"] = "Liga" } });
    Manager.Delete("Liga");
    Assert.False(Profiles.Exists("Liga"));
    Assert.Single(Directory.GetFiles(Path.Combine(Backups, "profiles", "Liga"), "*.json"));
    var s = Settings.Load(); Assert.Null(s.LastProfile); Assert.False(s.DefaultProfiles.ContainsKey("ACC"));
}

[Fact] public void Running_profile_cannot_be_deleted_or_renamed()
{
    Seed("Liga"); Running = "Liga";
    Assert.Throws<ProfileInUseException>(() => Manager.Delete("Liga"));
    Assert.Throws<ProfileInUseException>(() => Manager.Rename("Liga", "X"));
}

[Theory]
[InlineData("defaultSettings")] [InlineData("a/b")] [InlineData("liga")] [InlineData(" ")] [InlineData("x.")]
public void Bad_or_duplicate_names_are_rejected(string name) { Seed("Liga"); Assert.Throws<ProfileNameException>(() => Manager.Create(name, null)); }

[Fact] public void Polish_letters_and_spaces_are_allowed() { Manager.Create("Wyścig ligowy", null); Assert.True(Profiles.Exists("Wyścig ligowy")); }

[Fact] public void Create_without_source_copies_default_settings() { Manager.Create("Nowy", null); Assert.True(JsonNode.DeepEquals(Profiles.Read("defaultSettings"), Profiles.Read("Nowy"))); }

[Fact] public void WriteOverrides_returns_the_backup_of_the_previous_file() { Seed("Liga"); var b = Profiles.WriteOverrides("Liga", One("x", 1)); Assert.True(File.Exists(b)); Assert.Null(Profiles.WriteOverrides("Liga", One("x", 1))); }
```

(`defaultSettings` z fixtures; „liga” odrzucone jako duplikat bez względu na wielkość liter; `defaultSettings` nie da się usunąć ani przemianować — dopisz te dwa asserty.)

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: profile create, duplicate, rename, delete and per-game default`

---

### Task 4: Szkic zmian i wartości efektywne

**Files:**
- Create: `src/PitChief.Settings/Draft/SettingsDraft.cs`, `ValidationResult.cs`
- Test: `tests/PitChief.Tests/Settings/SettingsDraftTests.cs`

**Interfaces:**
- Consumes: `SchemaCatalog`, `SettingDefinition`.
- Produces:
  - `enum ValidationKind { Ok, Warning, Error }`, `sealed record ValidationResult(ValidationKind Kind, string? MessageKey)` — `MessageKey` to klucz tekstu UI (`SettingsInvalidNumber`, `SettingsOutOfRange`, `SettingsInvalidOption`, `SettingsPathMissing`)
  - `sealed class SettingsDraft(SchemaCatalog catalog, string profile, JsonObject userSettings)`: `string Profile`, `JsonNode? Saved(string key)`, `JsonNode? Effective(string key)`, `bool IsChanged(string key)` (efektywna ≠ domyślna), `bool IsPending(string key)`, `ValidationResult Set(string key, JsonNode? value)`, `ValidationResult SetText(string key, string text, CultureInfo culture)`, `void ResetToDefault(string key)`, `void Discard()`, `IReadOnlyDictionary<string, JsonNode?> Changes`, `int Count`, `event Action? Changed`, `void Rebase(JsonObject userSettings)` (nowy stan pliku; zmiany zostają)
  - Szkic przypisań: `IReadOnlyDictionary<string, ButtonPress?> BindingChanges`, `SetBinding(string action, ButtonPress? press)` (null = usuń przypisanie; przeniesienie przy konflikcie UI zapisuje jako dwa wpisy); `Count` = `Changes.Count + BindingChanges.Count` (`ButtonPress` z Core — w tym tasku utwórz `src/PitChief.Core/Input/ButtonPress.cs` z sygnaturą z Task 5)

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Effective_value_is_draft_then_profile_then_default() { /* klucz bez wpisu → domyślna; z wpisem → profil; po Set → szkic */ }
[Fact] public void Setting_back_to_the_saved_value_removes_the_change() { var d = Draft(("x_volume", 0.5)); d.Set("x_volume", 0.7); d.Set("x_volume", 0.5); Assert.Equal(0, d.Count); }
[Fact] public void Changed_means_different_from_default_not_from_profile() { /* profil = domyślna → IsChanged false */ }
[Fact] public void Reset_to_default_puts_the_default_into_the_draft() { }
[Theory]
[InlineData("0,5", "pl")] [InlineData("0.5", "pl")] [InlineData("0.5", "en")]
public void Float_text_accepts_comma_and_dot(string text, string culture)
{
    var d = Draft(); Assert.Equal(ValidationKind.Ok, d.SetText("acc_spotter_car_length", text, CultureInfo.GetCultureInfo(culture)).Kind);
    Assert.Equal(JsonValueKind.Number, d.Effective("acc_spotter_car_length")!.GetValueKind());
    Assert.Equal(0.5, d.Effective("acc_spotter_car_length")!.GetValue<double>());
}
[Fact] public void Float_with_whole_default_is_written_as_float() { /* default "5" typu Float → Set("…", 6) → Changes zawiera 6.0 jako double */ }
[Fact] public void Out_of_range_and_unknown_option_are_errors_and_do_not_enter_the_draft() { }
[Fact] public void Missing_path_is_only_a_warning() { }
[Fact] public void Managed_keys_cannot_be_set() { Assert.Equal(ValidationKind.Error, Draft().Set("enable_shared_memory", false).Kind); }
[Fact] public void Rebase_keeps_draft_and_takes_new_saved_values() { }
[Fact] public void Count_includes_binding_changes() { }
```

(Użyj `SchemaCatalog.FromJson` z małym schematem testowym z kluczami każdego typu, z `min`/`max`, opcjami i jednym `managed`.)

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: settings draft with effective values and validation`

---

### Task 5: `ControllerData`, przypisania i nasłuch DirectInput

**Files:**
- Modify: `src/PitChief.Settings/Controllers/ControllerDataStore.cs` (odczyt, zapis)
- Create: `src/PitChief.Settings/Controllers/ControllerDataFile.cs`, `ControllerBindings.cs`
- Create: `src/PitChief.Core/Input/IButtonListener.cs`, `InputDevice.cs` (`ButtonPress.cs` istnieje od Task 4)
- Create: `src/PitChief.Host/Input/DirectInputButtonListener.cs`; Modify: `src/PitChief.Host/PitChief.Host.csproj` (`Vortice.DirectInput`, najnowsza stabilna wersja wydana co najmniej 2 tygodnie temu — wpisz wersję w raporcie), `CompositionRoot.cs`
- Create: `tests/PitChief.Tests/Fakes/FakeButtonListener.cs`
- Test: `tests/PitChief.Tests/Settings/ControllerDataStoreTests.cs`, `ControllerBindingsTests.cs`

**Interfaces:**
- Produces:
  - Core: `sealed record ButtonPress(string DeviceGuid, string DeviceName, int DeviceType, int ButtonIndex, bool UsePov, int PovValue)`, `sealed record InputDevice(string Guid, string Name, int DeviceType)`, `interface IButtonListener { IReadOnlyList<InputDevice> Devices(); Task<ButtonPress?> WaitForPressAsync(TimeSpan timeout, CancellationToken ct); }` — null po upływie limitu; anulowanie → `OperationCanceledException`
  - `ControllerDataStore.Read(string profile) -> ControllerDataFile` (brak pliku → pusty plik z pustymi listami; zły JSON → `ProfileCorruptException`), `Write(string profile, ControllerDataFile file) -> string?` (ścieżka kopii), `RestoreBackup(string profile, string backupPath) -> string?`
  - `sealed class ControllerDataFile` — opakowanie `JsonObject` zachowujące nieznane pola: `IReadOnlyList<InputDevice> Devices`, `IReadOnlyList<ButtonAssignment> Assignments`, `ControllerDataFile WithAssignment(ButtonAssignment assignment)`, `ControllerDataFile WithDevice(InputDevice device)`, `JsonObject ToJson()`
  - `sealed record ButtonAssignment(string Action, string DeviceGuid, int ButtonIndex, bool UsePov, int PovValue, bool OpponentDataCommand, bool Available)`; `bool IsAssigned => DeviceGuid.Length > 0 && ButtonIndex >= 0`
  - `static class ControllerBindings { string? ConflictFor(ControllerDataFile file, ButtonPress press, string action); ControllerDataFile Assign(ControllerDataFile file, string action, ButtonPress press, bool moveFromConflict); ControllerDataFile Clear(ControllerDataFile file, string action); }` — „nieprzypisane” = `deviceGuid ""`, `buttonIndex -1`, `usePovData false`, `povValue 0`

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Round_trip_without_changes_is_semantically_identical() // każdy plik z Fixtures/Profiles/ControllerData
{ foreach (var p in FixtureProfiles) Assert.True(JsonNode.DeepEquals(Original(p), Store.Read(p).ToJson())); }

[Fact] public void Assign_sets_button_and_adds_unknown_device()
{
    var file = Store.Read("Assetto");
    var press = new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Button box", 24, 5, false, 0);
    var result = ControllerBindings.Assign(file, "talk_to_crew_chief", press, moveFromConflict: false);
    var a = result.Assignments.Single(x => x.Action == "talk_to_crew_chief");
    Assert.Equal((press.DeviceGuid, 5), (a.DeviceGuid, a.ButtonIndex));
    Assert.Contains(result.Devices, d => d.Guid == press.DeviceGuid && d.Name == "Button box" && d.DeviceType == 24);
    Assert.Equal(file.Assignments.Count, result.Assignments.Count);
}

[Fact] public void Keyboard_assignment_matches_crewchief_format() // dane M0: PitChief-Spike talk_to_crew_chief = klawiatura, 47
{
    var a = Store.Read("PitChief-Spike").Assignments.Single(x => x.Action == "talk_to_crew_chief");
    Assert.Equal(("6f1d2b61-d5a0-11cf-bfc7-444553540000", 47), (a.DeviceGuid, a.ButtonIndex));
}

[Fact] public void Conflict_is_reported_and_move_clears_the_other_action() { }
[Fact] public void Clear_resets_to_unassigned_values() { }
[Fact] public void Pov_press_is_stored_with_pov_value() { }
[Fact] public void Write_backs_up_and_keeps_ten() { }
[Fact] public void Missing_file_reads_as_empty_and_corrupt_file_throws() { }
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement Settings part; tests PASS.**
- [ ] **Step 4: Implement `DirectInputButtonListener`** (bez testów automatycznych — sprzęt): `DirectInput8Create`, urządzenia `GameControl` + `Keyboard` (+ `Device` z przyciskami), `SetCooperativeLevel(hwnd, Background | NonExclusive)` z uchwytem okna głównego (pobranym w wątku UI przez `WindowInteropHelper`), `Acquire`, odczyt stanu co 10 ms; pierwszy pomiar to stan bazowy, wygrywa pierwsze przejście przycisku z „puszczony” na „wciśnięty” (albo zmiana POV z `-1` na kierunek: `UsePov = true`, `PovValue` = wartość w setnych stopnia, `ButtonIndex` = indeks POV). Klawiatura: `ButtonIndex` = kod `Key` DirectInput. `DeviceType` = `DeviceInstance.Type` jako int, `DeviceName` = `ProductName` (kierownica w danych M0: „Driving: SIMAGIC Alpha Series Wheelbase” — sprawdź, czy CrewChief dokleja prefiks typu, i odtwórz ten sam format). Urządzenia zwalniane po każdym oczekiwaniu. Błąd DirectInput → `Devices()` zwraca tylko klawiaturę albo pustą listę, `WaitForPressAsync` loguje i zwraca null.
- [ ] **Step 5: Register** `IButtonListener` w `CompositionRoot`, `FakeButtonListener` (kolejka naciśnięć, licznik wywołań) w `UiTestContext`. Full suite green.
- [ ] **Step 6: Commit** `feat: controller data bindings and DirectInput button listener`

---

### Task 6: `ApplyCoordinator`, adaptery i pasek „Oczekujące zmiany”

**Files:**
- Create: `src/PitChief.Settings/Apply/ApplyCoordinator.cs`, `ApplyState.cs`, `ICrewChiefControl.cs`, `IDrivingStatus.cs`
- Create: `src/PitChief.UI/SupervisorCrewChiefControl.cs`, `RaceDrivingStatus.cs`, `SettingsSession.cs`, `Components/PendingChangesBar.razor`
- Modify: `src/PitChief.UI/Layout/MainLayout.razor` (pasek nad treścią), `CompositionRoot.cs`, `UiTestContext.cs`, `Resources/Strings*.resx`
- Test: `tests/PitChief.Tests/Settings/ApplyCoordinatorTests.cs`, `tests/PitChief.Tests/UI/PendingChangesBarTests.cs`

**Interfaces:**
- Produces:
  - `enum CrewChiefRunState { Stopped, Busy, Running }` (Busy = Starting / Restarting / Hung / Error / ForeignRunning)
  - `interface ICrewChiefControl { CrewChiefRunState State { get; } LaunchRequest? Running { get; } event Action? Changed; Task StopAsync(CancellationToken ct); Task StartAsync(LaunchRequest request, CancellationToken ct); }`
  - `interface IDrivingStatus { bool InSession { get; } bool InPit { get; } DateTimeOffset? LastTelemetryAt { get; } event Action? Changed; }`
  - `enum ApplyState { Clean, Draft, AskWhen, Pending, Applying, Error }`
  - `sealed class ApplyCoordinator(ProfileStore profiles, ControllerDataStore controllers, ICrewChiefControl crewChief, IDrivingStatus driving, IClock clock, ILogger<ApplyCoordinator> logger)`:
    `ApplyState State`, `SettingsDraft? Draft`, `string? LastError`, `bool CanUndo`, `event Action? Changed`,
    `void Open(SettingsDraft draft)`, `Task RequestApplyAsync()` (→ `AskWhen` gdy profil szkicu działa w CC i jesteśmy na torze, inaczej stosuje), `Task ApplyNowAsync()`, `void ApplyInPit()` (→ `Pending`), `void CancelPending()` (→ `Draft`), `Task TickAsync()` (wołane co 1 s i przy `Changed` obu źródeł: `Pending` + (`InPit` albo brak telemetrii > 10 s) → stosowanie), `Task UndoLastAsync()`, `bool ApplyBlocked` (CC w stanie `Busy`)
  - Stosowanie: jeśli `crewChief.Running?.ProfileName == Draft.Profile`: `StopAsync` → zapis → `StartAsync(ten sam request)`; w przeciwnym razie tylko zapis. Zapis = `profiles.WriteOverrides(profile, Changes)` + (gdy są `BindingChanges`) świeży `controllers.Read`, każdy wpis przez `ControllerBindings.Assign(..., moveFromConflict: false)` albo `Clear`, potem `controllers.Write`; zapamiętane ścieżki kopii dla `UndoLastAsync`. Błąd zapisu → `Error` + `LastError`, szkic zostaje, CC startuje dalej na poprzednim stanie pliku. Po sukcesie: nowy szkic na świeżym odczycie (`Clean`).
  - „Na torze” = `InSession && !InPit`.
  - `SettingsSession` (UI, singleton): trzyma `SchemaCatalog` (z `WithInstallDefaults` z `exe.config` aktywnej instalacji; brak pliku → bez), `ApplyCoordinator`, `ProfileManager`, timer 1 s wołający `TickAsync`; `OpenProfile(string profile)`; przekazuje `Changed` do UI.
  - `PendingChangesBar`: widoczny na każdej stronie w stanie `Pending` („Oczekujące zmiany: N”, „Zastosuj teraz”, „Anuluj”) i `Error` (komunikat, „Spróbuj ponownie”).

- [ ] **Step 1: Write failing tests** (fałszywe `ICrewChiefControl`, `IDrivingStatus`, `FakeClock`, katalogi tymczasowe):

```csharp
[Fact] public async Task Not_running_profile_is_saved_immediately_without_restart() { /* Running = inny profil → RequestApply → zapis, 0 Stop/Start, Clean */ }
[Fact] public async Task Off_track_applies_with_stop_write_start_in_that_order() { /* log wywołań: Stop, (plik zapisany po Stop), Start(ten sam request) */ }
[Fact] public async Task On_track_asks_when() { /* InSession, !InPit → AskWhen, nic nie zapisane */ }
[Fact] public async Task In_pit_choice_waits_until_pit_lane() { /* ApplyInPit → Pending; Tick bez zmian → Pending; InPit=true + Tick → stosowanie */ }
[Fact] public async Task Pending_applies_after_ten_seconds_without_telemetry() { /* LastTelemetryAt = now-9 s → Pending; now-11 s → stosowanie */ }
[Fact] public async Task Busy_crewchief_blocks_apply_and_pending_waits() { /* State=Busy → ApplyBlocked; Pending + InPit + Busy → czeka; Running → stosuje */ }
[Fact] public async Task External_changes_to_the_profile_survive() { /* po Open ktoś zapisuje inny klucz w pliku → apply → oba widoczne */ }
[Fact] public async Task Write_failure_keeps_the_draft_and_restarts_crewchief() { /* plik tylko do odczytu → Error, LastError, Draft.Count bez zmian, Start wywołany */ }
[Fact] public async Task Undo_restores_the_files_from_before_the_last_apply() { }
[Fact] public async Task Binding_changes_are_written_to_controller_data() { }
[Fact] public async Task Editing_while_pending_adds_to_the_draft() { }
```

  UI: `Pending_bar_shows_count_and_apply_now` (render `MainLayout`, coordinator w `Pending` → `#pending-changes` z „3”, klik „Zastosuj teraz” → zapis).
- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** `SupervisorCrewChiefControl` czyta `AppState.Supervisor` (brak → `Stopped`) i mapuje `SupervisorState`; `StartAsync` przez `AppController.LaunchAsync(request, takeOver: false, ct)` (te same kroki startu). `RaceDrivingStatus` z `IRaceStateStream.Current` (`InSession`, `Frame?.InPitlane`, `LastTelemetryAt`), subskrypcja 2 Hz.
- [ ] **Step 4: PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: apply coordinator with safe CrewChief restart and pending-changes bar`

---

### Task 7: Strona `/settings` — ustawienia CrewChief

**Files:**
- Create: `src/PitChief.UI/Pages/SettingsPage.razor`, `Components/SettingRow.razor`, `Components/ApplyWhenDialog.razor`
- Modify: `src/PitChief.UI/Layout/NavMenu.razor` (aktywny link `settings`; usuń mechanizm „wkrótce”, jeśli lista zostanie pusta, razem z testami, które go sprawdzają), `wwwroot/app.css`, `Resources/Strings*.resx`
- Test: `tests/PitChief.Tests/UI/SettingsPageTests.cs`

**Interfaces:**
- Consumes: `SettingsSession`, `SettingsDraft`, `SchemaCatalog`, `SettingGroups`, `ApplyCoordinator`.
- Produces: identyfikatory DOM używane w testach i w Task 8: `#settings-game`, `#settings-profile`, `#settings-search`, `#settings-apply` (tekst „Zastosuj (N)”), `#settings-discard`, `.settings-group[data-group]` (lewa kolumna z licznikiem `.count`), `.setting-row[data-key]` z `.changed-badge`, `.reset-default`, `details.advanced`; `#apply-when` z `#apply-now` i `#apply-in-pit`; `.managed-note` przy kluczach zarządzanych.

- [ ] **Step 1: Write failing tests** (bUnit; schemat testowy przez `SettingsSession` z `SchemaCatalog.FromJson`, profile w katalogu `UiTestContext`):

```csharp
[Fact] public void Game_filter_shows_game_and_common_settings_only() { /* gra ACC → acc_* i wspólne widoczne, rf2_* nie */ }
[Fact] public void Search_matches_polish_label_english_label_and_key() { }
[Fact] public void Core_first_advanced_collapsed() { }
[Fact] public void Editing_updates_apply_counter_and_changed_badge() { /* przełącznik → „Zastosuj (1)”, badge przy kluczu, licznik grupy */ }
[Fact] public void Reset_default_and_discard() { }
[Fact] public void Invalid_number_shows_message_and_does_not_count() { }
[Fact] public void Managed_setting_is_read_only_with_note() { }
[Fact] public void On_track_apply_asks_now_or_in_pit() { /* RaceStream w sesji, nie w boksie, CC działa na tym profilu → #apply-when; „W boksie” → pasek Pending */ }
[Fact] public void Unknown_keys_appear_in_new_group() { }
[Fact] public void Language_switch_changes_labels() { }
[Fact] public void Corrupt_profile_shows_message_and_restores_latest_backup() { /* zły JSON → #profile-corrupt, edycja niedostępna; „Przywróć ostatnią kopię” → ProfileStore.RestoreBackup(LatestBackup) i normalny widok */ }
[Fact] public void Missing_exe_config_shows_hint_and_uses_schema_defaults() { }
[Fact] public void Editing_is_locked_while_applying() { }
[Fact] public void Nav_link_to_settings_is_active() { }
```

- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement** wg spec §10: góra (gra — domyślnie `LastGameId`; profil — domyślnie profil uruchomionego CC albo `LastProfile`; wyszukiwarka; „Odrzuć”; „Zastosuj (N)” zablokowany przy `ApplyBlocked` z podpowiedzią), lewa kolumna grup (tylko grupy z widocznymi ustawieniami; wyszukiwanie pokazuje wyniki ze wszystkich grup), treść grupy (core, potem `<details class="advanced">`). `SettingRow` dobiera kontrolkę po typie: Bool — przełącznik; Int/Float — pole liczby, suwak + pole gdy `min` i `max`; Enum — `<select>` z etykietami opcji; String — pole tekstowe; Path — pole + „Przeglądaj” (`IFilePicker` dla `_exe`, `IFolderPicker` dla reszty). Opis rozwijany, nazwa klucza drobnym drukiem. Zmiana profilu albo gry przy niepustym szkicu → pytanie „Odrzucić N zmian?”. Teksty PL/EN w `.resx`.
- [ ] **Step 4: PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: settings page for CrewChief settings`

---

### Task 8: Profile, przyciski, ustawienia PitChief i domyślny profil na ekranie Start

**Files:**
- Create: `src/PitChief.UI/Components/ProfileMenu.razor`, `BindingsSection.razor`, `ButtonCaptureDialog.razor`, `PitChiefSection.razor`
- Modify: `src/PitChief.UI/Pages/SettingsPage.razor`, `Pages/Start.razor`, `AppController.cs` (jeśli zapis portu/folderu wymaga), `wwwroot/app.css`, `Resources/Strings*.resx`
- Test: `tests/PitChief.Tests/UI/SettingsPageTests.cs` (dopisane), `StartPageTests.cs` (dopisane)

**Interfaces:**
- Consumes: `ProfileManager`, `ControllerDataStore`, `ControllerBindings`, `IButtonListener`, `SettingsDraft.SetBinding`, `AppSettingsStore`, `AppController.SetLanguage`.
- Produces: DOM: `#profile-menu` (`#profile-new`, `#profile-duplicate`, `#profile-rename`, `#profile-delete`, `#profile-set-default`), `.settings-group[data-group="buttons"]`, `.binding-row[data-action]` z `.assign`, `.clear`; `#button-capture` (odliczanie, „Anuluj”, `#capture-move` przy konflikcie); `.settings-group[data-group="pitchief"]` z `#pc-language`, `#pc-folder`, `#pc-port`, `#pc-driver`, `#pc-shortcuts`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void New_profile_appears_in_list_and_is_selected() { }
[Fact] public void Delete_of_running_profile_is_disabled() { }
[Fact] public void Rename_with_duplicate_name_shows_error() { }
[Fact] public void Set_default_for_game_is_saved() { }
[Fact] public void Assign_button_captures_press_and_counts_as_change() { /* FakeButtonListener zwraca naciśnięcie → wiersz pokazuje urządzenie i przycisk, „Zastosuj (1)” */ }
[Fact] public void Capture_timeout_and_cancel_leave_binding_unchanged() { }
[Fact] public void Conflict_asks_to_move() { }
[Fact] public void Unavailable_actions_are_collapsed() { /* availableAction=false → w zwiniętej sekcji */ }
[Fact] public void PitChief_section_saves_immediately_and_validates_port() { /* 80 → błąd; 1884 → zapis w AppSettings, podpis „przy następnym starcie CrewChief” */ }
[Fact] public void Crewchief_folder_without_exe_is_rejected() { }
[Fact] public void Start_page_picks_default_profile_when_game_changes() { }
```

- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** Akcje: dostępne (`availableAction=true`) na górze, reszta w zwiniętej sekcji „Niedostępne w tej konfiguracji”; etykiety z `SchemaCatalog.ActionLabel`; urządzenie po nazwie z `devices` pliku (nieznane GUID → „nieznane urządzenie”). Okno przechwytywania: `WaitForPressAsync(TimeSpan.FromSeconds(10), ct)`, Esc i „Anuluj” anulują token; brak urządzeń poza klawiaturą → komunikat w oknie. Sekcja PitChief zapisuje od razu (`AppSettingsStore.Save`), język przez `AppController.SetLanguage`; „Podmień skróty” — ta sama akcja co na ekranie Start (`ShortcutReplacer`). Start: zmiana gry → `ProfileManager.DefaultFor(gameId)`, gdy istnieje.
- [ ] **Step 4: PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: profiles, button binding and PitChief settings on the settings page`

---

### Task 9: Test w grze i raport

**Files:**
- Create: `docs/superpowers/spikes/2026-11-xx-smoke-ac-m3.md`

- [ ] **Step 1:** Zbuduj Host, uruchom PitChief; użytkownik na kopii profilu (`PitChief-Spike`), AC przez Content Manager:
  1. zmiana ustawienia (np. głośność spottera) na torze → „W boksie” → wjazd do boksu → restart CC, zmiana słyszalna;
  2. przypisanie przycisku na kierownicy do `talk_to_crew_chief` → „Zastosuj” → sprawdzenie w oknie CrewChief („Pokaż oryginalne okno”);
  3. „Cofnij ostatnie zastosowanie” → stare wartości w pliku;
  4. nowy profil, zmiana nazwy, usunięcie; domyślny profil dla AC na ekranie Start;
  5. przełączenie języka i przejrzenie kilku grup po polsku.
- [ ] **Step 2:** Raport w formacie `docs/superpowers/spikes/2026-11-02-smoke-ac-m4-m5.md` (tabela kroków, błędy i poprawki, „Nie sprawdzone”).
- [ ] **Step 3: Commit** `test: AC smoke results for settings`
