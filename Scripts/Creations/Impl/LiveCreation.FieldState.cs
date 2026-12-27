using Godot;

namespace EnsembleRoot.Scripts.Creations;

public partial class LiveCreation
{
	// Stable across subset rebuilds: assembly indices are not stable.
	private readonly List<string> _fieldBodyKeys = [];
	private readonly Dictionary<int, (int Start, int Count)> _fieldAssetRanges = [];
	internal readonly record struct FieldMotion(Transform3D Transform, Vector3 Linear, Vector3 Angular, bool Sleeping);
	internal sealed record FieldState(Dictionary<string, FieldMotion> Bodies, Dictionary<int, int[]> Assets);

	internal FieldState CaptureLocalFieldState(HashSet<int> ids)
	{
		var groups = FieldBodies.Where(kv => ids.Contains(kv.Key)).Select(kv => kv.Value.ControlGroup).ToHashSet();
		var bodies = new Dictionary<string, FieldMotion>();
		foreach (var body in Assemblies)
			if (!body.IsKilled && groups.Contains(body.ControlGroup))
				bodies.Add(_fieldBodyKeys[body.Id], new(body.GlobalTransform, body.LinearVelocity, body.AngularVelocity, body.Sleeping));
		var assets = new Dictionary<int, int[]>();
		foreach (var id in ids)
			if (_fieldAssetRanges.TryGetValue(id, out var range))
			{
				var values = new int[range.Count];
				for (var i = 0; i < values.Length; ++i) values[i] = _replicatedStates[range.Start + i].Asset.State;
				assets.Add(id, values);
			}
		return new(bodies, assets);
	}

	internal void RestoreLocalFieldState(FieldState state)
	{
		foreach (var body in Assemblies)
			if (state.Bodies.TryGetValue(_fieldBodyKeys[body.Id], out var motion))
			{
				body.GlobalTransform = motion.Transform;
				body.LinearVelocity = motion.Linear;
				body.AngularVelocity = motion.Angular;
				body.Sleeping = motion.Sleeping;
				body.ResetPhysicsInterpolation();
			}
		foreach (var (id, values) in state.Assets)
			if (_fieldAssetRanges.TryGetValue(id, out var range) && range.Count == values.Length)
				for (var i = 0; i < values.Length; ++i) _replicatedStates[range.Start + i].Asset.State = values[i];
		foreach (var mechanism in _mechanisms) mechanism.Reset();
		_isResuming = true;
	}
}
