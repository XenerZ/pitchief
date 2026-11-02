namespace PitChief.Settings.Draft;

public enum ValidationKind
{
    Ok,
    Warning,
    Error,
}

/// <summary>Result of an edit; <see cref="MessageKey"/> is the UI text key (e.g. <c>SettingsOutOfRange</c>).</summary>
public sealed record ValidationResult(ValidationKind Kind, string? MessageKey)
{
    public static ValidationResult Ok { get; } = new(ValidationKind.Ok, null);

    public static ValidationResult Error(string messageKey) => new(ValidationKind.Error, messageKey);

    public static ValidationResult Warning(string messageKey) => new(ValidationKind.Warning, messageKey);
}
