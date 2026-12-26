using Godot;

namespace EnsembleRoot.Common.Input;

/// <summary>
///     Shared touch input state fed by the mobile HUD (virtual joystick, look area, action buttons)
///     and consumed by <c>CharacterController</c>, <c>PopperCam</c>, and building tools without
///     interfering with keyboard or mouse input.
/// </summary>
public static class TouchInput
{
	private static Vector2 _pendingLookDelta;

	/// <summary>Whether touch controls / crosshair targeting are currently active.</summary>
	public static bool IsEnabled { get; set; }

	/// <summary>Normalized movement vector from the left virtual joystick (X = right, Y = backward).</summary>
	public static Vector2 MoveVector { get; set; }

	/// <summary>Independent held virtual keys (steering, throttle, brake, auxiliary mechanical controls).</summary>
	public static readonly HashSet<Key> HeldKeys = [];

	/// <summary>Whether the touch Jump button is currently held down.</summary>
	public static bool JumpPressed { get; set; }

	/// <summary>Whether the mobile player has toggled crouch mode on.</summary>
	public static bool CrouchToggled { get; set; }

	public static bool Flying, Descend;
	public static bool RemoteActive { get; set; }

	/// <summary>Accumulates camera look delta in screen pixels from the right touch drag zone.</summary>
	public static void AddLookDelta(Vector2 pixelDelta) => _pendingLookDelta += pixelDelta;

	/// <summary>Returns and clears accumulated camera look delta.</summary>
	public static Vector2 ConsumeLookDelta()
	{
		var delta = _pendingLookDelta;
		_pendingLookDelta = Vector2.Zero;
		return delta;
	}

	/// <summary>Clears all transient held touch states (e.g., when opening a menu or leaving a session).</summary>
	public static void Reset()
	{
		MoveVector = Vector2.Zero;
		HeldKeys.Clear();
		JumpPressed = Descend = false;
		_pendingLookDelta = Vector2.Zero;
	}
}
