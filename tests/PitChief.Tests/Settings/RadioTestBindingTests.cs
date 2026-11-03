using PitChief.Settings.Controllers;

namespace PitChief.Tests.Settings;

/// <summary>The Start page's radio test: CrewChief's "replay last message" button, bound to a keyboard key PitChief can press.</summary>
public sealed class RadioTestBindingTests
{
    private static ControllerDataFile Fixture()
        => new(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SchemaFixtures.Path("Profiles/ControllerData/PitChief-Spike.json")))!.AsObject());

    [Fact]
    public void Unbound_action_gets_F15_on_the_keyboard()
    {
        var file = RadioTestBinding.EnsureBound(Fixture());

        Assert.Equal(RadioTestBinding.DefaultKey, RadioTestBinding.KeyboardKey(file));
        Assert.Contains(file.Devices, d => d.Guid == RadioTestBinding.KeyboardGuid);
    }

    [Fact]
    public void Own_binding_is_kept()
    {
        var mine = new PitChief.Core.Input.ButtonPress(RadioTestBinding.KeyboardGuid, "Keyboard", 19, 0x3B, false, 0);   // F1
        var file = ControllerBindings.Assign(Fixture(), RadioTestBinding.Action, mine, moveFromConflict: false);

        var result = RadioTestBinding.EnsureBound(file);

        Assert.Same(file, result);
        Assert.Equal(0x3B, RadioTestBinding.KeyboardKey(result));
    }

    [Fact]
    public void Wheel_binding_is_kept_and_has_no_key()
    {
        var wheel = new PitChief.Core.Input.ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Wheel", 21, 5, false, 0);
        var file = ControllerBindings.Assign(Fixture(), RadioTestBinding.Action, wheel, moveFromConflict: false);

        Assert.Same(file, RadioTestBinding.EnsureBound(file));
        Assert.Null(RadioTestBinding.KeyboardKey(file));
    }

    [Fact]
    public void F15_taken_by_another_action_is_not_stolen()
    {
        var f15 = new PitChief.Core.Input.ButtonPress(RadioTestBinding.KeyboardGuid, "Keyboard", 19, RadioTestBinding.DefaultKey, false, 0);
        var file = ControllerBindings.Assign(Fixture(), "toggle_mute", f15, moveFromConflict: false);

        var result = RadioTestBinding.EnsureBound(file);

        Assert.Null(RadioTestBinding.KeyboardKey(result));
        Assert.Equal("toggle_mute", ControllerBindings.ConflictFor(result, f15, RadioTestBinding.Action));
    }
}
