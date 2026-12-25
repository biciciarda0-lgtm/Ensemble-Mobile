using Godot;

namespace EnsembleRoot.Scripts.Assets.Wheels;

/// <summary>
///     Attaches shared, cached procedural 3D tire and rim meshes to sibling MeshInstance3D nodes
///     ("Mesh" and "Rim") so wheel scenes stay tiny, mobile-friendly, and visually distinct
///     without duplicating geometry or breaking Paintable/physics collision.
/// </summary>
[GlobalClass]
public partial class WheelVisual : Node3D
{
	[Export] public int ArchetypeId { get; set; }

	[Export] public NodePath TireMeshPath { get; set; } = new("../Mesh");

	[Export] public NodePath RimMeshPath { get; set; } = new("../Rim");

	public override void _Ready() => Apply();

	public void Apply()
	{
		var archetype = Enum.IsDefined(typeof(WheelArchetype), (byte)ArchetypeId)
			? (WheelArchetype)(byte)ArchetypeId
			: WheelArchetype.StandardCar;

		var (tireMesh, rimMesh) = WheelMeshFactory.GetOrCreateMeshes(archetype);

		if (GetNodeOrNull<MeshInstance3D>(TireMeshPath) is { } tireNode)
			tireNode.Mesh = tireMesh;

		if (GetNodeOrNull<MeshInstance3D>(RimMeshPath) is { } rimNode)
		{
			rimNode.Mesh = rimMesh;
			rimNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		}
	}
}
