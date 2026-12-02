using System.Globalization;
using Microsoft.Extensions.Logging;
using PitChief.Core;

namespace PitChief.UI;

/// <summary>App-level workflows behind the UI: the saved language at startup and the language switch.</summary>
public sealed class AppController(AppState state, AppSettingsStore settings, ILogger<AppController> logger)
{
    /// <summary>Applies the saved language.</summary>
    public Task StartupAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ApplyLanguage(settings.Load().Language);
        return Task.CompletedTask;
    }

    /// <summary>Switches the UI language ("pl" or "en"), saves it and re-renders without a restart.</summary>
    public void SetLanguage(string language)
    {
        var culture = ApplyLanguage(language);
        try
        {
            settings.Save(settings.Load() with { Language = culture.Name });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Could not save the language setting");
        }
    }

    private CultureInfo ApplyLanguage(string? language)
    {
        var culture = string.Equals(language, AppState.English.Name, StringComparison.OrdinalIgnoreCase)
            ? AppState.English
            : AppState.Polish;

        CultureInfo.DefaultThreadCurrentUICulture = culture;
        state.SetCulture(culture);
        return culture;
    }
}
