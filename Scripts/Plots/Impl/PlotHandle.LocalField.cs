using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots.Placement;
using Godot;

namespace EnsembleRoot.Scripts.Plots;

public partial class PlotHandle
{
	private readonly HashSet<int> _retainedFieldIds = [];
	private readonly List<int> _fieldBoxCandidates = [];
	internal bool HasRetainedField => _retainedFieldIds.Count != 0;
	internal bool IsRetainedFieldInstance(int id) => _retainedFieldIds.Contains(id);

	private void DisposeFieldCreation()
	{
		if (Creation is not { } previous) return;
		Creation = null;
		// Remove immediately at the tick boundary so old and rebuilt bodies
		// cannot coexist for a physics step. QueueFree is still safe for deletion.
		if (!IsStreaming) _dynamicInstances.RemoveChild(previous);
		previous.QueueFree();
	}

	internal bool CanBuildAgainstRetained(Obb box)
	{
		if (!HasRetainedField) return true;
		InstanceBoxes.Query(box with { Extents = box.Extents + Vector3.One * (4f * Epsilon) }, _fieldBoxCandidates);
		foreach (var id in _fieldBoxCandidates)
			if (IsRetainedFieldInstance(id) && InstanceBoxes.TryGet(id, out var other) &&
			    (box.Overlaps(other) || box.Abuts(other))) return false;
		return true;
	}

	// Local-only topology change. The multiplayer path remains ParkPlotAction.
	// A null selection opens an empty work area while every existing vehicle stays live.
	internal bool TryEditLocalGroup(int? selectedInstance)
	{
		if (IsStreaming || !IsSimulatedLocally || !_plot.IsSpawned ||
		    Creation is not { } live || live.Seats.Any(s => s.Occupant != null)) return false;
		var selectedGroup = -1;
		if (selectedInstance.HasValue)
		{
			if (!live.FieldBodies.TryGetValue(selectedInstance.Value, out var body)) return false;
			selectedGroup = body.ControlGroup;
		}
		var selected = live.FieldBodies.Where(kv => kv.Value.ControlGroup == selectedGroup).Select(kv => kv.Key).ToHashSet();
		var retained = live.FieldBodies.Keys.Where(id => !selected.Contains(id)).ToHashSet();
		var items = _plot.Instances.GetAll();
		if (selected.Count + retained.Count != items.Count || live.Assemblies.Any(b => b.IsKilled)) return false;

		var changes = new Dictionary<int, Transform3D>();
		if (selected.Count != 0)
		{
			var chassis = live.Seats.Select(s => s.Handle.Assembly).OfType<Assembly>().ToHashSet();
			var root = live.Assemblies.Where(b => b.ControlGroup == selectedGroup)
				.OrderByDescending(b => chassis.Contains(b)).ThenBy(b => b.TireRadius > 0f)
				.ThenByDescending(b => b.Mass).ThenBy(b => b.Id).First();
			// The selected empty vehicle becomes static at the captured pose. Never bypass clearance.
			// This is a local, unoccupied group only. Capture a coasting or overturned
			// chassis at its current pose. Clearance is checked on the complete captured pose before parking.
			if (!root.TryReadChassis(root.IsSimulated && root.LinearVelocity.IsFinite() && root.AngularVelocity.IsFinite(), out var current)
			    || !current.IsFinite()) return false;
			changes[selectedGroup] = OriginTransform.AffineInverse() * live.FieldDelta(root, current) * OriginTransform;
		}
		var poses = new List<ParkedPose>(items.Count);
		foreach (var item in items)
		{
			if (!selected.Contains(item.Id))
			{
				poses.Add(new(item.Id, item.Position, item.Rotation));
				continue;
			}
			var pose = (changes[selectedGroup] * GetInstanceTransform(item)).Orthonormalized();
			if (!pose.IsFinite()) return false;
			poses.Add(new(item.Id, pose.Origin / GridToWorldScale, pose.Basis.GetRotationQuaternion()));
		}
		if (!CanApplyParkedPoses([.. poses])) return false;
		// Prevent the rebuilt non-edited assemblies from accidentally welding to
		// the selected structure's new home geometry.
		var reserved = new ObbGrid();
		foreach (var pose in poses)
			if (retained.Contains(pose.Id))
				reserved.Add(pose.Id, PlotPlacement.GetBox(_plot.Instances.GetInstance(pose.Id)!.Asset.Id, pose.Position, pose.Rotation));
		var candidates = new List<Obb>();
		foreach (var pose in poses)
		{
			if (!selected.Contains(pose.Id)) continue;
			var box = PlotPlacement.GetBox(_plot.Instances.GetInstance(pose.Id)!.Asset.Id, pose.Position, pose.Rotation);
			reserved.Query(box with { Extents = box.Extents + Vector3.One * (4f * Epsilon) }, candidates);
			if (candidates.Any(box.Abuts)) return false;
		}
		// The live bodies of another group might have moved away from their
		// reserved design coordinates. Check their current bounds as well.
		var selectedBoxes = new ObbGrid();
		foreach (var pose in poses)
			if (selected.Contains(pose.Id))
				selectedBoxes.Add(pose.Id, Obb.From(GAssetManager.GetBoundary(_plot.Instances.GetInstance(pose.Id)!.Asset.Id),
					GridToWorld(pose.Position, pose.Rotation)));
		foreach (var body in live.Assemblies)
			if (body.ControlGroup != selectedGroup && body.Bounds.Size != Vector3.Zero &&
			    selectedBoxes.Overlaps(Obb.From(body.Bounds, body.GlobalTransform))) return false;
		var retainedState = live.CaptureLocalFieldState(retained);
		WriteFieldPoses(poses.Where(p => selected.Contains(p.Id)).ToArray());
		IsParkingInPlace = true;
		try { _plot.Despawn(); }
		finally { IsParkingInPlace = false; }
		_retainedFieldIds.UnionWith(retained);
		foreach (var id in retained)
		{
			var mirror = _handlesByInstanceId[id];
			mirror.Visible = false;
			mirror.ProcessMode = ProcessModeEnum.Disabled;
		}
		if (retained.Count > 0)
		{
			Creation = new LiveCreation { Name = "RetainedCreation", Plot = this, Origin = OriginTransform };
			_dynamicInstances.AddChild(Creation);
			Creation.Build(items.Where(i => retained.Contains(i.Id)));
			Creation.RestoreLocalFieldState(retainedState);
		}
		return true;
	}

	internal bool CanReleaseLocalField()
	{
		if (!HasRetainedField) return true;
		if (Creation is not { } live || live.Seats.Any(s => s.Occupant != null) ||
		    live.Assemblies.Any(b => b.IsKilled)) return false;
		var editing = new ObbGrid();
		foreach (var item in _plot.Instances.GetAll())
			if (!IsRetainedFieldInstance(item.Id))
				editing.Add(item.Id, Obb.From(GAssetManager.GetBoundary(item.Asset.Id),
					GridToWorld(item.Position, item.Rotation)));
		foreach (var body in live.Assemblies)
			if (body.Bounds.Size != Vector3.Zero &&
			    editing.Overlaps(Obb.From(body.Bounds, body.GlobalTransform))) return false;
		return true;
	}

	internal void ForgetRetainedField()
	{
		if (!HasRetainedField) return;
		Creation?.VacateSeats();
		Creation?.WakeNeighbors();
		DisposeFieldCreation();
		foreach (var id in _retainedFieldIds)
			if (_handlesByInstanceId.TryGetValue(id, out var mirror))
			{
				mirror.Visible = true;
				mirror.ProcessMode = ProcessModeEnum.Inherit;
			}
		_retainedFieldIds.Clear();
	}
}
