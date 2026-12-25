using System.Collections.Frozen;
using Godot;

namespace EnsembleRoot.Common.Input;

/// <summary>
///     The keys a creation's controller is pressing, as a mask over the keys assets can bind. It always holds the whole
///     state, so a lost update can't leave a key inverted.
/// </summary>
public readonly record struct InputState(ulong Mask)
{
	private const string BindingSuffix = "Key";
	private const float TouchAxisThreshold = 0.25f;

	private static readonly Key[] Keys =
	[
		.. Enumerable.Range(0, 26).Select(static letter => Key.A + letter),
		.. Enumerable.Range(0, 10).Select(static digit => Key.Key0 + digit),
		Key.Up, Key.Down, Key.Left, Key.Right, Key.Space, Key.Shift, Key.Ctrl, Key.Alt, Key.Tab, Key.Enter,
		Key.Backspace, Key.Comma, Key.Period, Key.Slash, Key.Semicolon, Key.Apostrophe, Key.Bracketleft,
		Key.Bracketright, Key.Minus, Key.Equal, Key.Backslash, Key.Quoteleft
	];

	private static readonly FrozenDictionary<Key, int> BitsByKey =
		Keys.Index().ToFrozenDictionary(static pair => pair.Item, static pair => pair.Index);

	public static bool IsBinding(string propertyName) => propertyName.EndsWith(BindingSuffix, StringComparison.Ordinal);

	public static bool IsBindable(Key key) => BitsByKey.ContainsKey(key);

	public static InputState Sample(IEnumerable<Key> keys)
	{
		if (InputSink.IsSunk)
			return default;

		var mask = 0UL;
		var move = TouchInput.MoveVector;
		var jump = TouchInput.JumpPressed;

		foreach (var key in keys)
			if (BitsByKey.TryGetValue(key, out var bit) &&
			    (Godot.Input.IsKeyPressed(key) || TouchInput.HeldKeys.Contains(key) || IsTouchPressed(key, move, jump)))
				mask |= 1UL << bit;

		return new InputState(mask);
	}

	public static InputState SampleRemote(IEnumerable<Key> keys)
	{
		if (!TouchInput.RemoteActive || InputSink.IsSunk) return default;
		var mask = 0UL;
		foreach (var key in keys)
			if (BitsByKey.TryGetValue(key, out var bit) && TouchInput.HeldKeys.Contains(key))
				mask |= 1UL << bit;
		return new InputState(mask);
	}

	private static bool IsTouchPressed(Key key, Vector2 move, bool jump) => key switch
	{
		Key.W or Key.Up => move.Y < -TouchAxisThreshold,
		Key.S or Key.Down => move.Y > TouchAxisThreshold,
		Key.A or Key.Left => move.X < -TouchAxisThreshold,
		Key.D or Key.Right => move.X > TouchAxisThreshold,
		Key.Space => jump,
		_ => false
	};

	public bool IsPressed(Key key) => BitsByKey.TryGetValue(key, out var bit) && ((Mask >> bit) & 1) is not 0;
}
