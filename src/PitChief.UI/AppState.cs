using System.Globalization;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Updates;

namespace PitChief.UI;

/// <summary>Everything the UI shows that outlives a single page: the install, the supervisor, the update check, the language.</summary>
/// <remarks>
/// One instance per app (registered as a singleton, shared by the Blazor UI and the WPF host). <see cref="Changed"/> can be
/// raised on any thread (supervisor status changes arrive on thread-pool threads); subscribers marshal to their own thread,
/// e.g. with <c>InvokeAsync(StateHasChanged)</c>.
/// </remarks>
public sealed class AppState
{
    public static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl");
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static readonly SupervisorStatus NoSupervisorStatus = new(SupervisorState.Stopped, null, null, []);

    private volatile CrewChiefInstall? _install;
    private CrewChiefSession? _session;
    private volatile UpdateCheckResult? _update;
    private volatile CultureInfo _culture = Polish;

    public event Action? Changed;

    /// <summary>The located CrewChief installation; null until found automatically or chosen in onboarding.</summary>
    public CrewChiefInstall? Install => _install;

    /// <summary>The supervisor and updater for <see cref="Install"/>; created once, after the install is known.</summary>
    public CrewChiefSession? Session => Volatile.Read(ref _session);

    public ICrewChiefSupervisor? Supervisor => Session?.Supervisor;

    /// <summary>The supervisor's status; Stopped while there is no supervisor yet.</summary>
    public SupervisorStatus Status => Supervisor?.Status ?? NoSupervisorStatus;

    /// <summary>True while a CrewChief started (or adopted) by PitChief is, or is about to be, running.</summary>
    public bool IsCrewChiefActive => Status.State is SupervisorState.Starting or SupervisorState.Running
        or SupervisorState.Hung or SupervisorState.Restarting;

    /// <summary>Result of the startup update check; null until it finished.</summary>
    public UpdateCheckResult? Update => _update;

    /// <summary>The UI language (neutral culture "pl" or "en").</summary>
    public CultureInfo Culture => _culture;

    public void SetInstall(CrewChiefInstall install)
    {
        _install = install ?? throw new ArgumentNullException(nameof(install));
        RaiseChanged();
    }

    /// <summary>Attaches the session once; later calls are ignored (there is one supervisor per app run).</summary>
    public void AttachSession(CrewChiefSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Interlocked.CompareExchange(ref _session, session, null) is not null) return;

        session.Supervisor.StatusChanged += OnStatusChanged;
        RaiseChanged();
    }

    public void SetUpdate(UpdateCheckResult? update)
    {
        _update = update;
        RaiseChanged();
    }

    public void SetCulture(CultureInfo culture)
    {
        _culture = culture ?? throw new ArgumentNullException(nameof(culture));
        RaiseChanged();
    }

    private void OnStatusChanged(SupervisorStatus status) => RaiseChanged();

    private void RaiseChanged()
    {
        var handlers = Changed;
        if (handlers is null) return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // One broken subscriber (e.g. a component being disposed) must not starve the others.
            }
        }
    }
}
