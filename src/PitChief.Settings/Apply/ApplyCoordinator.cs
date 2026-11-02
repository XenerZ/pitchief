using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Settings.Controllers;
using PitChief.Settings.Draft;

namespace PitChief.Settings.Apply;

/// <summary>
/// Applies a <see cref="SettingsDraft"/> safely (spec §8). A profile CrewChief is not running is written at once; the
/// running one only between stopping and starting CrewChief (M0/E7: CrewChief rewrites its profile on exit). On track
/// the user chooses "now" or "in the pits"; a pending apply runs on the first <see cref="TickAsync"/> in the pit lane
/// or after 10 s without telemetry. Every write keeps a backup, and the last apply can be undone.
/// </summary>
/// <remarks>
/// Runs are serialised and every decision (busy CrewChief, which profile it runs, whether the run is still wanted) is
/// taken again once the run holds the gate. While a run is in progress the draft refuses edits.
/// </remarks>
public sealed class ApplyCoordinator(
    ProfileStore profiles,
    ControllerDataStore controllers,
    ICrewChiefControl crewChief,
    IDrivingStatus driving,
    IClock clock,
    ILogger<ApplyCoordinator> logger)
{
    public static readonly TimeSpan NoTelemetryTimeout = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile StateBox? _state;
    private Undo? _undo;

    public event Action? Changed;

    public SettingsDraft? Draft { get; private set; }

    public ApplyState State => _state?.Value ?? (Draft is { Count: > 0 } ? ApplyState.Draft : ApplyState.Clean);

    public string? LastError { get; private set; }

    public bool CanUndo => _undo is not null && State != ApplyState.Applying;

    /// <summary>
    /// CrewChief is starting, restarting, hung or in error, or a CrewChief process runs that PitChief did not start:
    /// applying has to wait.
    /// </summary>
    public bool ApplyBlocked => crewChief.State == CrewChiefRunState.Busy
                                || (crewChief.State == CrewChiefRunState.Stopped && crewChief.IsProcessRunning);

    /// <summary>Makes <paramref name="draft"/> the one being edited; a pending apply or an error of the previous one is dropped.</summary>
    public void Open(SettingsDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (Draft is not null) Draft.Changed -= OnDraftChanged;
        Draft = draft;
        draft.Changed += OnDraftChanged;
        SetState(null);
    }

    /// <summary>"Apply": asks when the player is on track in the profile CrewChief runs, otherwise applies.</summary>
    public Task RequestApplyAsync()
    {
        if (Draft is not { Count: > 0 } draft || State is ApplyState.Applying or ApplyState.Pending) return Task.CompletedTask;

        if (RestartNeeded(draft) && driving.InSession && !driving.InPit)
        {
            SetState(ApplyState.AskWhen);
            return Task.CompletedTask;
        }

        return ApplyNowAsync();
    }

    /// <summary>"Now": applies at once, or waits (pending) while CrewChief is busy.</summary>
    public Task ApplyNowAsync()
    {
        if (Draft is not { Count: > 0 } draft) return Task.CompletedTask;
        if (ApplyBlocked)
        {
            SetState(ApplyState.Pending);
            return Task.CompletedTask;
        }

        return RunAsync(() => Draft == draft && draft.Count > 0 && State != ApplyState.Applying, () => ApplyAsync(draft), pendIfBlocked: true);
    }

    /// <summary>"In the pits".</summary>
    public void ApplyInPit()
    {
        if (Draft is { Count: > 0 } && State is ApplyState.AskWhen or ApplyState.Draft or ApplyState.Error) SetState(ApplyState.Pending);
    }

    public void CancelPending()
    {
        if (State is ApplyState.Pending or ApplyState.AskWhen) SetState(null);
    }

    /// <summary>Runs a pending apply once the player is in the pits, telemetry stopped or CrewChief no longer runs the profile.</summary>
    public Task TickAsync()
    {
        if (State != ApplyState.Pending || Draft is not { } draft || ApplyBlocked) return Task.CompletedTask;

        var noTelemetry = driving.LastTelemetryAt is not { } last || clock.UtcNow - last > NoTelemetryTimeout;
        if (!driving.InPit && !noTelemetry && RestartNeeded(draft)) return Task.CompletedTask;

        // Several ticks may queue (timer + events): only the first one that still finds the apply pending runs it.
        return RunAsync(() => State == ApplyState.Pending && Draft == draft, () => ApplyAsync(draft), pendIfBlocked: true);
    }

    /// <summary>Puts back the files as they were before the last successful apply (same stop → write → start path).</summary>
    public Task UndoLastAsync()
    {
        if (_undo is not { } undo || ApplyBlocked) return Task.CompletedTask;
        return RunAsync(() => _undo == undo, () => UndoAsync(undo), pendIfBlocked: false);
    }

    private async Task RunAsync(Func<bool> stillWanted, Func<Task> work, bool pendIfBlocked)
    {
        await _gate.WaitAsync();
        try
        {
            // Decided again inside the gate: an earlier run may have changed everything (C1 of the Task 6 review).
            if (!stillWanted()) return;
            if (ApplyBlocked)
            {
                if (pendIfBlocked) SetState(ApplyState.Pending);
                return;
            }

            await work();
        }
        catch (Exception e)
        {
            // Never leave the coordinator in Applying (the draft would stay locked).
            logger.LogError(e, "Applying settings failed unexpectedly");
            LastError = e.Message;
            SetState(ApplyState.Error);
        }
        finally
        {
            Draft?.SetLocked(false);
            _gate.Release();
            Changed?.Invoke();
        }
    }

    private async Task ApplyAsync(SettingsDraft draft)
    {
        if (draft.Count == 0)
        {
            // Everything was undone while waiting: nothing to write, so no restart either.
            SetState(null);
            return;
        }

        var changes = draft.Changes.ToDictionary(c => c.Key, c => c.Value?.DeepClone());
        var bindings = draft.BindingChanges.ToDictionary(b => b.Key, b => b.Value);
        string? profileBackup = null;
        string? controllerBackup = null;

        var ok = await WithCrewChiefStoppedAsync(draft, draft.Profile, () =>
        {
            if (changes.Count > 0) profileBackup = profiles.WriteOverrides(draft.Profile, changes);
            if (bindings.Count == 0) return;

            try
            {
                var file = controllers.Read(draft.Profile);
                foreach (var (action, press) in bindings)
                    file = press is null ? ControllerBindings.Clear(file, action) : ControllerBindings.Assign(file, action, press, moveFromConflict: false);
                controllerBackup = controllers.Write(draft.Profile, file);
            }
            catch
            {
                // All or nothing: CrewChief restarts on the profile as it was (spec §11).
                if (profileBackup is not null) profiles.RestoreBackup(draft.Profile, profileBackup);
                throw;
            }
        });

        if (!ok) return;

        _undo = new Undo(draft.Profile, profileBackup, controllerBackup);
        draft.Rebase(UserSettings(draft.Profile));
        draft.ClearApplied();
        logger.LogInformation("Applied {Settings} setting(s) and {Buttons} button change(s) to profile {Profile}",
            changes.Count, bindings.Count, draft.Profile);
        SetState(null);
    }

    private async Task UndoAsync(Undo undo)
    {
        var ok = await WithCrewChiefStoppedAsync(Draft, undo.Profile, () =>
        {
            if (undo.ProfileBackup is { } p) profiles.RestoreBackup(undo.Profile, p);
            if (undo.ControllerBackup is { } c) controllers.RestoreBackup(undo.Profile, c);
        });
        if (!ok) return;

        _undo = null;
        if (Draft is { } draft && draft.Profile == undo.Profile) draft.Rebase(UserSettings(undo.Profile));
        logger.LogInformation("Undid the last apply to profile {Profile}", undo.Profile);
        SetState(null);
    }

    /// <summary>
    /// Runs <paramref name="write"/>; when CrewChief runs <paramref name="profile"/>, only after stopping it (and checking
    /// that its process is gone), and starts it again with the same game and profile even when the write fails. False
    /// (state Error) when nothing or not everything was written.
    /// </summary>
    private async Task<bool> WithCrewChiefStoppedAsync(SettingsDraft? draft, string profile, Action write)
    {
        draft?.SetLocked(true);
        SetState(ApplyState.Applying);
        var restart = crewChief.Running is { } running && SameProfile(running.ProfileName, profile) ? running : null;
        Exception? failure = null;
        var startAgain = restart is not null;
        try
        {
            if (restart is not null)
            {
                await crewChief.StopAsync(CancellationToken.None);
                if (crewChief.IsProcessRunning)
                {
                    // Writing now would be overwritten when CrewChief exits (M0/E7); leave it running as it is.
                    startAgain = false;
                    throw new InvalidOperationException("CrewChief did not stop, so its profile was not changed.");
                }
            }

            write();
        }
        catch (Exception e)
        {
            failure = e;
        }

        if (startAgain)
        {
            try
            {
                await crewChief.StartAsync(restart!, CancellationToken.None);
            }
            catch (Exception e)
            {
                // The files are written; the supervisor reports the failed start on its own.
                logger.LogWarning(e, "CrewChief did not start again after applying settings");
            }
        }

        if (failure is null) return true;

        logger.LogWarning(failure, "Applying settings to profile {Profile} failed", profile);
        LastError = failure.Message;
        SetState(ApplyState.Error);
        return false;
    }

    private bool RestartNeeded(SettingsDraft draft)
        => crewChief.Running is { } running && SameProfile(running.ProfileName, draft.Profile);

    private JsonObject UserSettings(string profile)
        => profiles.Read(profile)["userSettings"] as JsonObject ?? [];

    private void OnDraftChanged()
    {
        // An edit after a failed apply starts a fresh attempt; AskWhen/Pending keep waiting with the larger draft.
        // An emptied draft (discarded, or every edit put back) no longer waits for the pits.
        if (_state?.Value == ApplyState.Error
            || (_state?.Value is ApplyState.Pending or ApplyState.AskWhen && Draft is { Count: 0 }))
        {
            SetState(null);
        }
        else
        {
            Changed?.Invoke();
        }
    }

    private void SetState(ApplyState? state)
    {
        _state = state is { } s ? new StateBox(s) : null;
        if (state is null) LastError = null;
        Changed?.Invoke();
    }

    private static bool SameProfile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed record StateBox(ApplyState Value);

    private sealed record Undo(string Profile, string? ProfileBackup, string? ControllerBackup);
}
