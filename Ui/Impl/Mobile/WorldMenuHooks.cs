namespace EnsembleRoot.Ui.Mobile;

/// <summary>Descriptor for optional tools plugged into the mobile HUD during Round 2 (e.g. lift tool, remote, wiring).</summary>
public sealed record ExternalToolRegistration(
	string Id,
	string TurkishLabel,
	string EnglishLabel,
	Action OnActivated);

/// <summary>
///     Clean integration points for Round 2 development (GPT):
///     - World save / auto-save callback
///     - Prebuilt suspension test vehicle spawn & reset (left intentionally unbound in Round 1)
///     - External tools (yellow lift/move tool, Evertech-style remote control, visual wiring)
/// </summary>
public static class WorldMenuHooks
{
	private static readonly List<ExternalToolRegistration> ExternalTools = [];

	/// <summary>Optional save handler triggered from the World dropdown menu (or future auto-save).</summary>
	public static Action? SaveWorldHandler { get; set; }

	/// <summary>Round 2 integration hook for spawning the prebuilt suspension test vehicle. Null until implemented.</summary>
	public static Action? SpawnTestVehicleHandler { get; set; }

	/// <summary>Round 2 integration hook for resetting the test vehicle. Null until implemented.</summary>
	public static Action? ResetTestVehicleHandler { get; set; }

	/// <summary>Registered external tools that appear cleanly inside the mobile HUD when Round 2 adds them.</summary>
	public static IReadOnlyList<ExternalToolRegistration> RegisteredTools => ExternalTools;

	public static event Action? HooksChanged;

	public static void RegisterExternalTool(ExternalToolRegistration tool)
	{
		ExternalTools.RemoveAll(existing => string.Equals(existing.Id, tool.Id, StringComparison.OrdinalIgnoreCase));
		ExternalTools.Add(tool);
		HooksChanged?.Invoke();
	}

	public static void UnregisterExternalTool(string id)
	{
		if (ExternalTools.RemoveAll(existing => string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase)) > 0)
			HooksChanged?.Invoke();
	}

	public static bool CanSpawnTestVehicle => SpawnTestVehicleHandler is not null;
	public static bool CanResetTestVehicle => ResetTestVehicleHandler is not null;
}
