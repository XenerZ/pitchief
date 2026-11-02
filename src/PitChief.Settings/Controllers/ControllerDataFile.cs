using System.Text.Json.Nodes;
using PitChief.Core.Input;

namespace PitChief.Settings.Controllers;

/// <summary>One entry of <c>buttonAssignments</c>; unassigned = device GUID "" and button -1.</summary>
public sealed record ButtonAssignment(
    string Action,
    string DeviceGuid,
    int ButtonIndex,
    bool UsePov,
    int PovValue,
    bool OpponentDataCommand,
    bool Available)
{
    public bool IsAssigned => DeviceGuid.Length > 0 && ButtonIndex >= 0;
}

/// <summary>
/// An immutable view of a ControllerData file (<c>{ devices: [...], buttonAssignments: [...] }</c>, M0/E6). Changes
/// return a new file; fields PitChief does not know are kept as they are.
/// </summary>
public sealed class ControllerDataFile
{
    private const string DevicesKey = "devices";
    private const string AssignmentsKey = "buttonAssignments";

    private readonly JsonObject _json;

    public ControllerDataFile(JsonObject json)
    {
        ArgumentNullException.ThrowIfNull(json);
        _json = json;
        Devices = (_json[DevicesKey] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(d => new InputDevice((string?)d["guid"] ?? "", (string?)d["deviceName"] ?? "", (int?)d["deviceType"] ?? 0))
            .ToList();
        Assignments = (_json[AssignmentsKey] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(a => new ButtonAssignment(
                (string?)a["action"] ?? "",
                (string?)a["deviceGuid"] ?? "",
                (int?)a["buttonIndex"] ?? -1,
                (bool?)a["usePovData"] ?? false,
                (int?)a["povValue"] ?? 0,
                (bool?)a["opponentDataCommand"] ?? false,
                (bool?)a["availableAction"] ?? true))
            .ToList();
    }

    public static ControllerDataFile Empty => new(new JsonObject { [DevicesKey] = new JsonArray(), [AssignmentsKey] = new JsonArray() });

    public IReadOnlyList<InputDevice> Devices { get; }

    public IReadOnlyList<ButtonAssignment> Assignments { get; }

    /// <summary>Sets the button of <paramref name="assignment"/>'s action (appends the action when the file has none).</summary>
    public ControllerDataFile WithAssignment(ButtonAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        var json = (JsonObject)_json.DeepClone();
        var list = json[AssignmentsKey] as JsonArray ?? [];
        json[AssignmentsKey] = list;

        var entry = list.OfType<JsonObject>().FirstOrDefault(a => (string?)a["action"] == assignment.Action);
        if (entry is null)
        {
            entry = new JsonObject
            {
                ["action"] = assignment.Action,
                ["opponentDataCommand"] = assignment.OpponentDataCommand,
                ["availableAction"] = assignment.Available,
            };
            list.Add(entry);
        }

        entry["deviceGuid"] = assignment.DeviceGuid;
        entry["buttonIndex"] = assignment.ButtonIndex;
        entry["usePovData"] = assignment.UsePov;
        entry["povValue"] = assignment.PovValue;
        return new ControllerDataFile(json);
    }

    /// <summary>Adds the device to <c>devices</c> unless a device with its GUID is listed.</summary>
    public ControllerDataFile WithDevice(InputDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (Devices.Any(d => string.Equals(d.Guid, device.Guid, StringComparison.OrdinalIgnoreCase))) return this;

        var json = (JsonObject)_json.DeepClone();
        var list = json[DevicesKey] as JsonArray ?? [];
        json[DevicesKey] = list;
        list.Add(new JsonObject { ["deviceName"] = device.Name, ["deviceType"] = device.DeviceType, ["guid"] = device.Guid });
        return new ControllerDataFile(json);
    }

    public JsonObject ToJson() => (JsonObject)_json.DeepClone();
}

/// <summary>Assigning and clearing buttons in a <see cref="ControllerDataFile"/>.</summary>
public static class ControllerBindings
{
    /// <summary>Another action already on the same button (or POV direction) of the same device, or null.</summary>
    public static string? ConflictFor(ControllerDataFile file, ButtonPress press, string action)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(press);
        return file.Assignments.FirstOrDefault(a => a.Action != action && a.IsAssigned && SameButton(a, press))?.Action;
    }

    public static ControllerDataFile Assign(ControllerDataFile file, string action, ButtonPress press, bool moveFromConflict)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(press);

        if (moveFromConflict && ConflictFor(file, press, action) is { } other) file = Clear(file, other);

        var current = file.Assignments.FirstOrDefault(a => a.Action == action)
            ?? new ButtonAssignment(action, "", -1, false, 0, false, true);
        return file
            .WithAssignment(current with
            {
                DeviceGuid = press.DeviceGuid,
                ButtonIndex = press.ButtonIndex,
                UsePov = press.UsePov,
                PovValue = press.UsePov ? press.PovValue : 0,
            })
            .WithDevice(new InputDevice(press.DeviceGuid, press.DeviceName, press.DeviceType));
    }

    public static ControllerDataFile Clear(ControllerDataFile file, string action)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Assignments.FirstOrDefault(a => a.Action == action) is { } current
            ? file.WithAssignment(current with { DeviceGuid = "", ButtonIndex = -1, UsePov = false, PovValue = 0 })
            : file;
    }

    private static bool SameButton(ButtonAssignment a, ButtonPress press)
        => string.Equals(a.DeviceGuid, press.DeviceGuid, StringComparison.OrdinalIgnoreCase)
           && a.ButtonIndex == press.ButtonIndex
           && a.UsePov == press.UsePov
           && (!press.UsePov || a.PovValue == press.PovValue);
}
