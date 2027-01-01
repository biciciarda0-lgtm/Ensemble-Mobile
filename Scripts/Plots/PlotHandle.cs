using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots.Outlines;
using EnsembleRoot.Scripts.Plots.Placement;
using Godot;

// ReSharper disable MemberCanBePrivate.Global

namespace EnsembleRoot.Scripts.Plots;

[GlobalClass]
public partial class PlotHandle : Node3D
{
	private const string BoundaryPath = "Boundary/Definition";
	private const string FloorMeshPath = "Floor/Mesh";

	private static readonly StringName FineGridSpacingParameter = "fine_spacing";

	private Transform3D? _originTransform;
	private PlotOutline? _outline;
	private GdPlot _plot = null!;

	[Export(PropertyHint.Range, "0,0,1,or_greater,hide_slider")]
	public int Id { get; set; } = None;

	[Export(PropertyHint.Range, "-1,0,1,or_greater,hide_slider")]
	public int MaxOccupantCount { get; set; }

	[Export(PropertyHint.Range, "-1,0,1,or_greater,hide_slider")]
	public int MaxTotalInstanceCount { get; set; }

	// The static instances' space, on whose plane the floor's surface is authored
	public Transform3D OriginTransform => _originTransform ??= GetNode<Node3D>(StaticInstancesPath).GlobalTransform;

	public Transform3D BoundaryTransform { get; private set; }
	public Vector3 BoundarySize { get; private set; }

	public Vector3 GridBoundarySize { get; private set; }

	/// <summary>Per-plot live field editor flushed strictly on physics tick boundaries.</summary>
	public LiveFieldEditor FieldEditor { get; } = new();

	public static string GetZoneStructureId(int plotId, int instanceId) => $"p{plotId}:{instanceId}";

	private readonly HashSet<string> _editors = [];
	internal bool GuestDriving { get; set; }
	internal bool Shared => _editors.Count > 0;
	internal bool CanEdit(string playerId) => _editors.Contains(playerId);
	private void Revoke(GdOccupant member) => _editors.Remove(member.Player.Id);
	private void ResetEditors(GdOccupant? _) { GuestDriving = false; _editors.Clear(); }

	internal void ShareCurrentMembers(bool enable)
	{
		_editors.Clear();
		if (enable)
			foreach (var member in _plot.Occupants.GetAll())
				if (member.Player.Id != _plot.Occupants.Owner?.Player.Id) _editors.Add(member.Player.Id);
	}

	public override void _Ready()
	{
		_plot = GPlots.GetPlot(Id)!;
		_plot.Occupants.OwnerChanged += ResetEditors;
		_plot.Occupants.Removed += Revoke;

		var boundary = GetNode<CollisionShape3D>(BoundaryPath);
		BoundaryTransform = boundary.GlobalTransform;
		BoundarySize = boundary.Shape.GetDebugMesh().GetAabb().Size;
		GridBoundarySize = BoundarySize / GridToWorldScale;

		ReadyInstances();
		ReadySimulation();
		ReadySpawning();
	}

	public override void _ExitTree()
	{
		_plot.Occupants.OwnerChanged -= ResetEditors;
		_plot.Occupants.Removed -= Revoke;
		ExitSpawning();
		ExitSimulation();
		ExitInstances();
	}

	public override void _PhysicsProcess(double delta)
	{
		FieldEditor.FlushTickBoundary();
		WatchSimulator(delta);
		UpdateInput(delta);
	}

	public Vector3 WorldToGrid(Vector3 worldPosition) =>
		OriginTransform.AffineInverse() * worldPosition / GridToWorldScale;

	public Transform3D GridToWorld(Vector3 gridPosition, Quaternion rotation) =>
		OriginTransform * new Transform3D(new Basis(rotation), gridPosition * GridToWorldScale);

	/// <summary>Sets the spacing of the floor grid's finest lines in meters, or the grid's own with null.</summary>
	public void SetFineGridSpacing(float? spacing) =>
		GetNode<MeshInstance3D>(FloorMeshPath).SetInstanceShaderParameter(
			FineGridSpacingParameter, spacing ?? default(Variant));

	public void SetOutline(Color? color, bool hasMarchingAnts)
	{
		if (color is not { } tint)
		{
			if (IsInstanceValid(_outline))
				_outline.Lower();

			return;
		}

		var bounds = PlotPlacement.GetBounds(this);
		var outlineTransform = GlobalTransform.AffineInverse() * OriginTransform;
		if (!IsInstanceValid(_outline) || _outline.IsQueuedForDeletion() || !_outline.Bounds.IsEqualApprox(bounds))
		{
			if (IsInstanceValid(_outline) && !_outline.IsQueuedForDeletion())
				_outline.QueueFree();

			_outline = new PlotOutline
			{
				Name = "Outline",
				Bounds = bounds,
				Transform = outlineTransform
			};

			AddChild(_outline);
		}
		else
		{
			_outline.Transform = outlineTransform;
		}

		_outline.Raise(tint, hasMarchingAnts);
	}
}
