using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Assets.Components;
using Godot;

namespace EnsembleRoot.Scripts.Creations;

public partial class Assembly
{
	private readonly List<Action> _blockBatchRestorers = [];

	// Restores every active rigid-block MultiMesh batch back to individual meshes safely.
	internal void RestoreRigidBlocks()
	{
		if (_blockBatchRestorers.Count == 0) return;
		var restorers = _blockBatchRestorers.ToArray();
		_blockBatchRestorers.Clear();
		foreach (var restore in restorers)
			restore();
	}

	private static bool CanBatchGeometry(MeshInstance3D node) =>
		node.ExtraCullMargin == 0f &&
		node.VisibilityRangeBegin == 0f &&
		node.VisibilityRangeEnd == 0f &&
		node.VisibilityRangeBeginMargin == 0f &&
		node.VisibilityRangeEndMargin == 0f &&
		node.VisibilityRangeFadeMode == GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled &&
		node.GIMode == GeometryInstance3D.GIModeEnum.Static &&
		node.CustomAabb == default;

	// Only the four rigid cuboids. Joints, translucent paints, excluded/custom-cull meshes and preview nodes stay individual.
	// Instance slots never participate in raycasts, simulation, saves or replication.
	internal void BatchRigidBlocks(Action<Transform3D>? onSubmitted = null)
	{
		if (IsKilled || _pieces.Count < 3) return;
		var groups = new Dictionary<(Mesh Mesh, Material Paint, Vector3 Cell, uint Layers,
			GeometryInstance3D.ShadowCastingSetting Shadow, bool IgnoreOcclusion),
			List<(AssetHandle Handle, MeshInstance3D Node, Paintable Paint, Transform3D Pose)>>();
		foreach (var body in _pieces)
		{
			if (!GodotObject.IsInstanceValid(body) ||
			    body is not AssetHandle { AssetId: 0 or 8 or 22 or 26, Visible: true } handle ||
			    handle.GetComponent<Paintable>() is not { HasAlpha: false } paint ||
			    handle.GetNodeOrNull<MeshInstance3D>("Mesh") is not { Visible: true, Mesh: BoxMesh mesh,
				    MaterialOverlay: null, MaterialOverride: BaseMaterial3D material } node ||
			    paint.Excluded.Contains(node) ||
			    !CanBatchGeometry(node) ||
			    material.Transparency != BaseMaterial3D.TransparencyEnum.Disabled ||
			    node.GetSurfaceOverrideMaterial(0) != null || node.TopLevel || handle.TopLevel)
				continue;

			var pose = handle.Transform * node.Transform;
			var key = (mesh, (Material)material, (pose.Origin / 12f).Round(), node.Layers, node.CastShadow,
				node.IgnoreOcclusionCulling);
			if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
			list.Add((handle, node, paint, pose));
		}

		foreach (var (key, entries) in groups)
		{
			if (entries.Count < 3) continue;
			var meshAabb = key.Mesh.GetAabb();
			var combinedAabb = entries[0].Pose * meshAabb;
			var buffer = new MultiMesh
			{
				TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
				Mesh = key.Mesh,
				InstanceCount = entries.Count
			};
			for (var i = 0; i < entries.Count; i++)
			{
				var pose = entries[i].Pose;
				buffer.SetInstanceTransform(i, pose);
				if (i > 0) combinedAabb = combinedAabb.Merge(pose * meshAabb);
				onSubmitted?.Invoke(pose);
			}
			buffer.CustomAabb = combinedAabb;
			var batch = new MultiMeshInstance3D
			{
				Multimesh = buffer,
				MaterialOverride = key.Paint,
				Layers = key.Layers,
				CastShadow = key.Shadow,
				IgnoreOcclusionCulling = key.IgnoreOcclusion,
				CustomAabb = combinedAabb
			};
			AddChild(batch);

			// Repainting, detaching, freeing or exiting tree on any member restores the group safely.
			var restored = false;
			Action? restore = null;
			restore = () =>
			{
				if (restored) return;
				restored = true;
				_blockBatchRestorers.Remove(restore!);
				if (GodotObject.IsInstanceValid(batch))
				{
					batch.Visible = false;
					batch.QueueFree();
				}
				foreach (var entry in entries)
				{
					if (GodotObject.IsInstanceValid(entry.Handle))
						entry.Handle.TreeExiting -= restore;
					if (GodotObject.IsInstanceValid(entry.Node))
					{
						entry.Node.TreeExiting -= restore;
						entry.Node.Visible = true;
					}
					if (GodotObject.IsInstanceValid(entry.Paint) && entry.Paint.RestoreIndividualMesh == restore)
						entry.Paint.RestoreIndividualMesh = null;
				}
			};
			_blockBatchRestorers.Add(restore);
			foreach (var entry in entries)
			{
				entry.Node.Visible = false;
				entry.Paint.RestoreIndividualMesh = restore;
				entry.Handle.TreeExiting += restore;
				entry.Node.TreeExiting += restore;
			}
		}
	}
}
