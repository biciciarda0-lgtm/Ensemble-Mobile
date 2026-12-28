using System.Diagnostics;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Adornments;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Assets.Components;
using EnsembleRoot.Scripts.Assets.Wheels;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Scripts.Plots.Placement;
using Godot;
using Serilog;

namespace EnsembleRoot.Tooling.Tools;

public enum RotationSpace : byte
{
	Global,
	Local
}

public partial class ConstructTool : ToolBase
{
	public const float DefaultSnappingIncrementLinear = 1f;
	public const float DefaultSnappingIncrementAngularRadians = float.Pi / 2;

	private const float LinearSmoothingRate = 40f;
	private const float AngularSmoothingRate = 36f;

	private const float AxisTieTolerance = 1 / 1024f;
	private const float PreviewOpacity = 3 / 4f;
	private const double FlashDuration = 1 / 8d;
	private const int MaxExtraPreviews = 64;

	public static readonly StringName ToggleAction = "tool_construct_toggle";
	public static readonly Color Theme = new("#40A0FF");

	private static readonly StringName RotateXAction = "tool_construct_rotate_x";
	private static readonly StringName RotateYAction = "tool_construct_rotate_y";
	private static readonly StringName RotateZAction = "tool_construct_rotate_z";

	private static readonly StringName TranslucentShaderMeta = "translucent_shader";
	private static readonly StringName OpacityParameter = "opacity";

	private static readonly Color InvalidTint = Colors.Red;

	private readonly PlacementSolver _solver = new();
	private readonly List<AssetHandle> _extraPreviews = [];
	private readonly List<(Vector3 Position, Quaternion Rotation)> _pendingExtraPlacements = [];

	private AxialHighlight? _axialHighlight;
	private Vector3 _gridPosition;
	private Vector3 _lastHitNormal = Vector3.Up;
	private Basis _attachmentFrame = Basis.Identity;
	private Basis _batchFrame = Basis.Identity;
	private Quaternion _batchRotation = Quaternion.Identity;
	private Vector3 _batchNormal = Vector3.Up;
	private bool _isActive;
	private AssetHandle? _preview;
	private Quaternion _rotation = Quaternion.Identity;
	private Quaternion _placementRotation = Quaternion.Identity;
	private SolidHighlight? _solidHighlight;
	private PlacementState? _state;
	private Transform3D _targetTransform;
	private SymmetryAxes _symmetryAxes = SymmetryAxes.None;
	private Vector3 _symmetryPlaneOrigin = Vector3.Zero;
	private BatchBuildMode _batchMode = BatchBuildMode.Single;
	private Vector3? _batchAnchor;

	public override Color ThemeColor => Theme;

	public RotationSpace RotationSpace { get; set; } = RotationSpace.Global;

	public float? SnappingIncrementLinear
	{
		get;
		set
		{
			field = value;
			UpdateGrid();
		}
	} = DefaultSnappingIncrementLinear;

	public float SnappingIncrementAngularRadians { get; set; } = DefaultSnappingIncrementAngularRadians;

	public int AssetId { get; private set; }

	/// <summary>Active X/Y/Z symmetry mirror flags in plot grid space.</summary>
	public SymmetryAxes SymmetryAxes
	{
		get => _symmetryAxes;
		set
		{
			if (_symmetryAxes == value) return;
			_symmetryAxes = value;
			SymmetryChanged?.Invoke();
		}
	}

	/// <summary>Origin of the symmetry mirror plane in local plot grid coordinates.</summary>
	public void SetSymmetryPlaneAtPreview()
	{
		if (_preview is { Visible: true }) SymmetryPlaneOrigin = _gridPosition;
	}

	public Vector3 SymmetryPlaneOrigin
	{
		get => _symmetryPlaneOrigin;
		set
		{
			_symmetryPlaneOrigin = value;
			SymmetryChanged?.Invoke();
		}
	}

	/// <summary>Active batch placement mode (Single, Line, Rectangle, BulkDelete).</summary>
	public BatchBuildMode BatchMode
	{
		get => _batchMode;
		set
		{
			if (_batchMode == value) return;
			_batchMode = value;
			_batchAnchor = null;
			LastBatchWasClamped = false;
			BatchChanged?.Invoke();
		}
	}

	/// <summary>Current start cell for Line/Rectangle/BulkDelete batch operations, or null if waiting for first tap.</summary>
	public Vector3? BatchAnchor => _batchAnchor;

	/// <summary>True when the most recent batch preview hit <see cref="BatchPlacementHelper.MaxBatchCount" />.</summary>
	public bool LastBatchWasClamped { get; private set; }

	/// <summary>Number of extra valid mirrored/batched preview cells currently queued.</summary>
	public int PendingExtraCount => _pendingExtraPlacements.Count;

	/// <summary>Last hovered grid position in local plot coordinates.</summary>
	public Vector3 CurrentGridPosition => _gridPosition;

	/// <summary>Last hovered surface normal in local plot coordinates.</summary>
	public Vector3 CurrentHitNormal => _lastHitNormal;

	private bool CanPlace => _state is PlacementState.Valid;
	private bool IsSnapping => SnappingIncrementLinear is > 0;

	public event Action<int>? AssetIdChanged;
	public event Action<Vector3.Axis>? Rotated;
	public event Action? SymmetryChanged;
	public event Action? BatchChanged;

	public void ToggleSymmetryAxis(SymmetryAxes axis) => SymmetryAxes ^= axis;

	public void ClearBatchAnchor()
	{
		_batchAnchor = null;
		LastBatchWasClamped = false;
		HideExtraPreviews();
		BatchChanged?.Invoke();
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!_isActive || InputSink.IsSunk)
			return;

		if (@event.IsActionPressed(RotateXAction))
			RotateX();
		else if (@event.IsActionPressed(RotateYAction))
			RotateY();
		else if (@event.IsActionPressed(RotateZAction))
			RotateZ();
		else if (ToolCommon.IsTriggerPressed(@event))
			TryPlace();
	}

	public override void _Process(double delta)
	{
		if (_preview is not { Visible: true } preview)
			return;

		var current = preview.GlobalTransform;
		if (current.IsEqualApprox(_targetTransform))
		{
			if (current != _targetTransform) preview.GlobalTransform = _targetTransform;
			return;
		}

		var linearWeight = IsSnapping ? Smoothing.GetWeight(LinearSmoothingRate, delta) : 1f;
		var angularWeight = Smoothing.GetWeight(AngularSmoothingRate, delta);

		var rotation = current.Basis.GetRotationQuaternion().Normalized()
			.Slerp(_targetTransform.Basis.GetRotationQuaternion().Normalized(), angularWeight);

		preview.GlobalTransform = new Transform3D(
			new Basis(rotation) * Basis.FromScale(_targetTransform.Basis.Scale),
			current.Origin.Lerp(_targetTransform.Origin, linearWeight));
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_isActive)
			UpdatePlacement();
	}

	public void RotateX() => Rotate(Vector3.Right, Vector3.Axis.X);
	public void RotateY() => Rotate(Vector3.Up, Vector3.Axis.Y);
	public void RotateZ() => Rotate(Vector3.Back, Vector3.Axis.Z);

	public void ResetRotation() => SetRotation(Quaternion.Identity);

	public void SetRotation(Quaternion rotation)
	{
		_rotation = rotation.Normalized();

		// The last evaluation was for the old rotation, so placing waits for the next one
		_state = null;
	}

	public void SetAsset(int id)
	{
		if (AssetId == id)
			return;

		AssetId = id;
		_batchAnchor = null;
		AssetIdChanged?.Invoke(id);

		var wasActive = _isActive;
		UpdateActive();

		if (wasActive && _isActive)
			RebuildPreview();
	}

	protected override void OnEnable()
	{
		UpdateActive();
		UpdateGrid();
	}

	protected override void OnDisable()
	{
		_batchAnchor = null;
		UpdateActive();
		UpdateGrid();
	}

	// While placing, the plot's finest lines are where edges snap, unless that's coarser than its cells
	private void UpdateGrid() =>
		PlotGrids.FineSpacing = IsEnabled && IsSnapping
			? MathF.Min(SnappingIncrementLinear!.Value, 1) * GridToWorldScale
			: null;

	private void UpdateActive()
	{
		var isActive = IsEnabled && GAssetManager.GetPackedOrNull(AssetId) is not null;

		if (isActive == _isActive)
			return;

		_isActive = isActive;

		if (isActive)
			RebuildPreview();
		else
			DestroyPreview();
	}

	private void UpdatePlacement()
	{
		if (ToolCommon.LocalHandle is not { } plot || ToolCommon.CastCursorRay(GetViewport()) is not { } hit)
		{
			HidePreview();
			return;
		}

		var toPlot = plot.OriginTransform.AffineInverse();
		var normal = (toPlot.Basis * hit.Normal).Normalized();
		var surface = toPlot * hit.Position;
		var target = GetHitBox(plot, hit.Collider);
		_attachmentFrame = Basis.Identity;
		_placementRotation = _rotation;
		var terrain = target is null && PlotPlacement.OpenWorldFreeBuildEnabled && !PlotHandle.IsStreaming &&
			hit.Collider is CollisionObject3D body && (body.CollisionLayer & PhysicsLayers.World) != 0;

		if (TrySnapRotatingPort(hit, toPlot, out _gridPosition))
		{
			_attachmentFrame = new Basis(_placementRotation);
		}
		else if (IsSnapping && target is { } face)
		{
			// The clicked part owns the frame and the grid phase, including a fractional
			// floor offset. Never round this contact back to the plot's world lattice.
			_attachmentFrame = face.Basis.Orthonormalized();
			var localNormal = ToGridAxis(_attachmentFrame.Transposed() * normal);
			normal = _attachmentFrame * localNormal;
			_placementRotation = (_attachmentFrame.GetRotationQuaternion() * _rotation).Normalized();
			var localBox = PlotPlacement.GetBox(AssetId, Vector3.Zero, _rotation);
			var center = PlacementSolver.FaceCenter(face.Extents, localBox.Envelope,
				_attachmentFrame.Transposed() * (surface - face.Center), localNormal,
				SnappingIncrementLinear!.Value * GridToWorldScale);
			_gridPosition = (face.Center + _attachmentFrame * (center - localBox.Center)) / GridToWorldScale;
		}
		else
		{
			if (IsSnapping) normal = ToGridAxis(normal);
			var box = PlotPlacement.GetBox(AssetId, surface / GridToWorldScale, _rotation);
			var cellSize = IsSnapping ? SnappingIncrementLinear * GridToWorldScale : null;
			box = _solver.Settle(PlacementSolver.Contact(box, surface, normal, target), plot.InstanceBoxes,
				PlotPlacement.GetBounds(plot).Position.Y, normal, cellSize);
			var origin = box.Center - box.Basis * GAssetManager.GetBoundary(AssetId).GetCenter();
			if (cellSize is { } cell)
				origin = PlacementSolver.SnapToLattice(origin, MathF.Min(cell, GridToWorldScale));
			_gridPosition = origin / GridToWorldScale;
			if (terrain && normal.Y > 0f)
			{
				if (!PlotPlacement.TrySnapGridPositionToTerrain(plot, _gridPosition, AssetId, _placementRotation, out var snapped))
				{
					HidePreview();
					return;
				}
				_gridPosition = snapped;
			}
		}
		if (_batchAnchor is { } start && _batchMode is BatchBuildMode.Line or BatchBuildMode.Rectangle)
		{
			var local = (_batchFrame.Transposed() * (_gridPosition - start)).Round();
			if (_batchMode == BatchBuildMode.Rectangle)
				local -= _batchNormal * local.Dot(_batchNormal);
			_gridPosition = start + _batchFrame * local;
			_placementRotation = _batchRotation;
		}
		_lastHitNormal = normal;

		UpdateAlignmentFeedback(hit, plot);
		_state = PlotPlacement.Evaluate(plot, AssetId, _gridPosition, _placementRotation);

		if (_state is PlacementState.OutOfBounds)
		{
			ClearPortIndicators();
			_preview!.Visible = false;
			HideExtraPreviews();
			return;
		}

		_targetTransform = plot.GridToWorld(_gridPosition, _placementRotation);

		if (!_preview!.Visible || IsSnapping)
			_preview.GlobalTransform = _targetTransform;

		_preview.Visible = true;
		_axialHighlight!.Visible = CanPlace;
		_solidHighlight!.Visible = !CanPlace;

		UpdateExtraPreviews(plot);
	}

	private void UpdateExtraPreviews(PlotHandle plot)
	{
		_pendingExtraPlacements.Clear();
		LastBatchWasClamped = false;

		if (_batchMode is BatchBuildMode.Single && _symmetryAxes is SymmetryAxes.None)
		{
			for (var i = 0; i < _extraPreviews.Count; i++)
				if (_extraPreviews[i].Visible)
					_extraPreviews[i].Visible = false;
			return;
		}

		_previewBaseTransforms.Clear();

		// 1. Batch cells (Line or Rectangle) if anchor is set
		if (_batchMode is BatchBuildMode.Line or BatchBuildMode.Rectangle && _batchAnchor is { } anchor)
		{
			var end = _batchFrame.Transposed() * (_gridPosition - anchor);
			var batch = _batchMode is BatchBuildMode.Line
				? BatchPlacementHelper.ComputeLine(Vector3.Zero, end)
				: BatchPlacementHelper.ComputeRectangle(Vector3.Zero, end, _batchNormal);

			LastBatchWasClamped = batch.WasClamped;
			foreach (var cell in batch.Cells)
				_previewBaseTransforms.Add((anchor + _batchFrame * cell, _placementRotation));
		}
		else
		{
			_previewBaseTransforms.Add((_gridPosition, _placementRotation));
		}

		// 2. Symmetry mirroring on top of base cells (respecting MaxBatchCount cap)
		_previewAllCandidates.Clear();
		for (var b = 0; b < _previewBaseTransforms.Count; b++)
		{
			var (pos, rot) = _previewBaseTransforms[b];
			var mirrored = SymmetryHelper.ComputePlacements(AssetId, pos, rot, _symmetryAxes, _symmetryPlaneOrigin);
			foreach (var entry in mirrored)
			{
				if (_previewAllCandidates.Count >= BatchPlacementHelper.MaxBatchCount)
				{
					LastBatchWasClamped = true;
					break;
				}
				_previewAllCandidates.Add((entry.Position, entry.Rotation));
			}
			if (_previewAllCandidates.Count >= BatchPlacementHelper.MaxBatchCount)
				break;
		}

		// Filter out the primary preview position itself and validate bounds/collision
		var extraIndex = 0;
		for (var c = 0; c < _previewAllCandidates.Count; c++)
		{
			var (pos, rot) = _previewAllCandidates[c];
			if (pos.DistanceSquaredTo(_gridPosition) < 0.0001f)
				continue;

			if (PlotPlacement.Evaluate(plot, AssetId, pos, rot) is not PlacementState.Valid)
				continue;

			_pendingExtraPlacements.Add((pos, rot));

			if (extraIndex < MaxExtraPreviews)
			{
				var extra = GetOrCreateExtraPreview(extraIndex);
				if (extra is not null)
				{
					extra.GlobalTransform = plot.GridToWorld(pos, rot);
					extra.Visible = true;
				}
				extraIndex++;
			}
		}

		for (var i = extraIndex; i < _extraPreviews.Count; i++)
			_extraPreviews[i].Visible = false;
	}

	private AssetHandle? GetOrCreateExtraPreview(int index)
	{
		if (index < _extraPreviews.Count)
			return _extraPreviews[index];

		if (GAssetManager.GetPackedOrNull(AssetId) is not { } packed)
			return null;

		var preview = packed.Instantiate<AssetHandle>();
		preview.Name = $"ExtraPreview_{index}";
		preview.SetCollisionLayers(0, 0);
		preview.InputRayPickable = false;
		preview.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
		preview.Visible = false;

		AddChild(preview);

		ApplyPreviewVisuals(preview);

		MakeTranslucent(preview);
		_extraPreviews.Add(preview);
		return preview;
	}

	// Wheel cylinders are centered on local Y. Their contact plane must stay
	// on the shaft even when a wide tire needs a half-cell origin.
	public bool AutoSnapMechanical { get; set; } = true;
	public AlignmentCheckResult? LastAlignmentCheck { get; private set; }
	private MeshInstance3D? _portIndicators;
	private ImmediateMesh? _portMesh;
	private StandardMaterial3D? _portMaterial;
	private readonly List<(Vector3 Position, Quaternion Rotation)> _previewBaseTransforms = [];
	private readonly List<(Vector3 Position, Quaternion Rotation)> _previewAllCandidates = [];
	private readonly List<(Vector3 A, Vector3 B, Color Color)> _portLineSegments = [];

	private static void ApplyPreviewVisuals(AssetHandle preview)
	{
		for (var i = 0; i < preview.GetChildCount(); i++)
			if (preview.GetChild(i) is WheelVisual wheel)
				wheel.Apply();
		for (var i = 0; i < preview.GetChildCount(); i++)
		{
			var child = preview.GetChild(i);
			if (child is Paintable paintable)
				paintable.PaintDefaults(preview);
		}
	}
	private bool _portMeshHasGeometry;
	private ulong _lastPortTargetId;
	private Transform3D _lastPortTargetTransform;
	private int _lastPortAssetId;
	private Transform3D _lastPortPreviewTransform;
	private Vector3 _lastPortHitPosition;
	private bool _portCacheValid;

	// Wheel cylinders and bearings are centered on local Y. Supports all 6 orientations (including upside-down hubs),
	// dual tires, varying widths, and optional auto-centering disable.
	private bool TrySnapRotatingPort(ToolRayHit hit, Transform3D toPlot, out Vector3 position)
	{
		position = default;
		if (!IsSnapping || !AutoSnapMechanical ||
		    (!WheelCatalog.IsWheelAsset(AssetId) && AssetId is not (200 or 201 or 202 or 203 or 204 or 205 or 206 or 207)) ||
		    ToolCommon.FindInHierarchy<AssetHandle>(hit.Collider) is not { } hub ||
		    !ToolCommon.IsHandleLocal(hub)) return false;

		// Use the selected output's axis, even when the differential is tilted.
		// The shaft is centred independently of the wheel's odd/even grid footprint.
		var shaft = toPlot * hub.GlobalTransform;
		var frame = shaft.Basis.Orthonormalized();
		var hitNormal = (toPlot.Basis * hit.Normal).Normalized();
		var localAxis = Vector3.Up;
		Vector3? contact = null;
		if (MotorProfiles.IsMotorAsset(hub.AssetId) || hub.AssetId is 15 or 16)
		{
			if (hub.GetNodeOrNull<Node3D>("Head") != hit.Collider) return false;
		}
		else
		{
			if (hub.AssetId is not (200 or 201 or 202 or 203 or 204 or 205 or 207)) return false;
			var port = MechanicalAlignment.FindNearestPort(hub.AssetId, hub.GlobalTransform, hit.Position);
			if (port is not { Kind: MechanicalPortKind.RotatingOutput }) return false;
			localAxis = port.LocalNormal;
			contact = port.LocalPosition;
		}
		var axis = frame * localAxis;
		if (hitNormal.Dot(axis) < .96f) return false;
		var output = GAssetManager.GetBoundary(hub.AssetId);
		var input = GAssetManager.GetBoundary(AssetId);
		var aligned = new Quaternion(Vector3.Up, localAxis);
		// Retain manual roll about the shaft, without reversing the input face.
		var roll = Mathf.Abs(_rotation.X) + Mathf.Abs(_rotation.Z) < .0001f ? _rotation : Quaternion.Identity;
		_placementRotation = (frame.GetRotationQuaternion() * aligned * roll).Normalized();
		var face = contact ?? (output.GetCenter() + localAxis * (.5f * output.Size.Dot(localAxis.Abs())));
		var inputCenterOffset = MechanicalAlignment.TryGetPreferredInputPort(AssetId, out var inputPort)
			? new Vector3(inputPort.LocalPosition.X, MathF.Min(inputPort.LocalPosition.Y, input.GetCenter().Y - .5f * input.Size.Y), inputPort.LocalPosition.Z)
			: input.GetCenter() - Vector3.Up * (.5f * input.Size.Y);
		position = MechanicalAlignment.ComputeShaftCenteredOrigin(
			shaft, face, localAxis, _placementRotation, inputCenterOffset, GridToWorldScale);
		return true;
	}

	public void TryPlace()
	{
		if (LocalPlot is null)
			return;

		// Two-tap workflow for Line / Rectangle / BulkDelete modes
		if (_batchMode is BatchBuildMode.Line or BatchBuildMode.Rectangle or BatchBuildMode.BulkDelete)
		{
			if (_batchAnchor is null)
			{
				if (_preview is { Visible: true } || _batchMode is BatchBuildMode.BulkDelete)
				{
					_batchAnchor = _gridPosition;
					_batchFrame = _attachmentFrame;
					_batchRotation = _placementRotation;
					_batchNormal = ToGridAxis(_batchFrame.Transposed() * _lastHitNormal);
					ToolCommon.PlaySound(ToolCommon.AffirmSound);
					BatchChanged?.Invoke();
				}
				return;
			}

			if (_batchMode is BatchBuildMode.BulkDelete)
			{
				GToolManager.Destruct.TryBulkDelete(_batchAnchor.Value, _gridPosition, _lastHitNormal);
				_batchAnchor = null;
				HideExtraPreviews();
				BatchChanged?.Invoke();
				return;
			}

			var batchItems = new List<(int AssetId, Vector3 Position, Quaternion Rotation)>();
			if (CanPlace)
				batchItems.Add((AssetId, _gridPosition, _placementRotation));
			foreach (var (pos, rot) in _pendingExtraPlacements)
				batchItems.Add((AssetId, pos, rot));

			_batchAnchor = null;
			HideExtraPreviews();
			BatchChanged?.Invoke();

			if (batchItems.Count > 0)
			{
				UndoRedo.AddMany(batchItems);
				ToolCommon.PlaySound(ToolCommon.AffirmSound);
				Log.Verbose("Submitted batch placement of {Count} asset(s) (id={AssetId})", batchItems.Count, AssetId);
			}
			else
			{
				ToolCommon.PlaySound(ToolCommon.DissentSound);
			}

			return;
		}

		// Standard Single placement (+ optional symmetry mirrors as a single UndoRedo edit)
		if (CanPlace)
		{
			if (_pendingExtraPlacements.Count > 0)
			{
				var all = new List<(int AssetId, Vector3 Position, Quaternion Rotation)>(_pendingExtraPlacements.Count + 1)
				{
					(AssetId, _gridPosition, _placementRotation)
				};
				foreach (var (pos, rot) in _pendingExtraPlacements)
					all.Add((AssetId, pos, rot));

				UndoRedo.AddMany(all);
			}
			else
			{
				UndoRedo.Add(AssetId, _gridPosition, _placementRotation);
			}

			ToolCommon.PlaySound(ToolCommon.AffirmSound);

			Log.Verbose(
				"Submitted placement of asset {AssetId} (Position={Position}, Rotation={Rotation}, Mirrors={Mirrors})",
				AssetId, _gridPosition, _placementRotation, _pendingExtraPlacements.Count);

			return;
		}

		if (_preview is { Visible: true })
		{
			ToolCommon.PlaySound(ToolCommon.DissentSound);
			Flash();
		}

		if (_state is { } state)
			Log.Verbose("Cannot place asset {AssetId}: {State}", AssetId, state);
	}

	private static Obb? GetHitBox(PlotHandle plot, Node3D collider) =>
		ToolCommon.FindInHierarchy<AssetHandle>(collider) is { } handle && ToolCommon.IsHandleLocal(handle) &&
		plot.InstanceBoxes.TryGet(handle.InstanceId, out var box)
			? box
			: null;

	// A surface at exactly 45 degrees, like the Wedge's slope, is a top, wherever float noise leaves its normal
	private static Vector3 ToGridAxis(Vector3 normal)
	{
		var abs = normal.Abs();
		var axis = abs.Y + AxisTieTolerance >= MathF.Max(abs.X, abs.Z) ? Vector3.Axis.Y :
			abs.X >= abs.Z ? Vector3.Axis.X : Vector3.Axis.Z;

		var gridAxis = Vector3.Zero;
		gridAxis[(int)axis] = MathF.Sign(normal[(int)axis]);

		return gridAxis;
	}

	private void RebuildPreview()
	{
		DestroyPreview();

		if (GAssetManager.GetPackedOrNull(AssetId) is not { } packed)
			return;

		_preview = packed.Instantiate<AssetHandle>();
		_preview.Name = "Preview";
		_preview.SetCollisionLayers(0, 0);
		_preview.InputRayPickable = false;
		_preview.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
		_preview.Visible = false;

		AddChild(_preview);

		ApplyPreviewVisuals(_preview);

		MakeTranslucent(_preview);

		var bounds = GAssetManager.GetBoundary(AssetId);
		_axialHighlight = new AxialHighlight
		{
			Name = "Valid Highlight", Aabb = bounds, OriginEdgesOnly = true, Target = _preview
		};

		_solidHighlight = new SolidHighlight
		{
			Name = "Invalid Highlight", Aabb = bounds, Tint = InvalidTint, Target = _preview
		};

		_preview.AddChild(_axialHighlight);
		_preview.AddChild(_solidHighlight);
	}

	// GeometryInstance3D.Transparency is ignored outside Forward+. Surfaces without a material draw with the default
	// one, so they get a new one to fade. Shader materials fade only through a translucent variant of their shader,
	// named by their metadata, with an opacity uniform.
	private static void MakeTranslucent(Node root)
	{
		foreach (var node in root.FindChildren("*", nameof(MeshInstance3D), true, false))
		{
			var mesh = (MeshInstance3D)node;

			for (var surface = 0; surface < mesh.GetSurfaceOverrideMaterialCount(); surface++)
				if (MakeTranslucent(mesh.GetActiveMaterial(surface)) is { } material)
					mesh.SetSurfaceOverrideMaterial(surface, material);

			// It would outrank the translucent copies of itself
			mesh.MaterialOverride = null;
		}
	}

	private static Material? MakeTranslucent(Material? active)
	{
		switch (active is null ? new StandardMaterial3D() : active.Duplicate())
		{
			case BaseMaterial3D material:
				material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
				material.AlbedoColor = material.AlbedoColor with { A = material.AlbedoColor.A * PreviewOpacity };

				return material;

			case ShaderMaterial material when
				material.HasMeta(TranslucentShaderMeta) && material.GetMeta(TranslucentShaderMeta).Obj is Shader shader:
				material.Shader = shader;
				material.SetShaderParameter(OpacityParameter, PreviewOpacity);

				return material;

			default:
				return null;
		}
	}

	private void DestroyPreview()
	{
		_preview?.QueueFree();
		_preview = null;
		_axialHighlight = null;
		_solidHighlight = null;
		_state = null;

		foreach (var extra in _extraPreviews)
			extra.QueueFree();
		_extraPreviews.Clear();
		_pendingExtraPlacements.Clear();
	}

	private void HideExtraPreviews()
	{
		foreach (var extra in _extraPreviews)
			extra.Visible = false;
		_pendingExtraPlacements.Clear();
	}

	private void HidePreview()
	{
		ClearPortIndicators();
		_preview?.Visible = false;
		HideExtraPreviews();
		_state = null;
	}

	private void Flash() =>
		_solidHighlight!.CreateTween()
			.TweenProperty(_solidHighlight, nameof(SolidHighlight.Tint), InvalidTint, FlashDuration)
			.From(Colors.White);

	private void Rotate(Vector3 direction, Vector3.Axis axis)
	{
		var increment = new Quaternion(direction, SnappingIncrementAngularRadians);

		SetRotation(RotationSpace switch
		{
			RotationSpace.Global => increment * _rotation,
			RotationSpace.Local => _rotation * increment,
			_ => throw new UnreachableException()
		});

		Rotated?.Invoke(axis);
	}

	private void ClearPortIndicators()
	{
		LastAlignmentCheck = null;
		_portCacheValid = false;
		if (_portMeshHasGeometry && _portMesh is not null)
		{
			_portMesh.ClearSurfaces();
			_portMeshHasGeometry = false;
		}
		if (_portIndicators is not null && IsInstanceValid(_portIndicators) && _portIndicators.Visible)
			_portIndicators.Visible = false;
	}

	private void AddPortLine(Vector3 a, Vector3 b, Color color)
	{
		if (a.IsFinite() && b.IsFinite())
			_portLineSegments.Add((a, b, color));
	}

	private void AddPortCross(Vector3 center, Vector3 normal, Color color, float radius = 0.14f)
	{
		if (!center.IsFinite() || !normal.IsFinite() || !float.IsFinite(radius) || radius <= 0f)
			return;
		var n = normal.LengthSquared() > 1e-6f ? normal.Normalized() : Vector3.Up;
		var refAxis = MathF.Abs(n.Dot(Vector3.Up)) < 0.9f ? Vector3.Up : Vector3.Right;
		var u = n.Cross(refAxis).Normalized() * radius;
		var v = n.Cross(u).Normalized() * radius;
		AddPortLine(center - u, center + u, color);
		AddPortLine(center - v, center + v, color);
		AddPortLine(center, center + n * (radius * 1.4f), color);
	}

	private void EnsurePortIndicatorNode()
	{
		if (_portIndicators is not null && IsInstanceValid(_portIndicators))
			return;

		_portMesh = new ImmediateMesh();
		_portMeshHasGeometry = false;
		_portMaterial = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			VertexColorUseAsAlbedo = true,
			NoDepthTest = true
		};
		_portIndicators = new MeshInstance3D
		{
			Name = "MechanicalPortIndicators",
			Mesh = _portMesh,
			MaterialOverride = _portMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_portIndicators);
	}

	private void CommitPortLines()
	{
		if (_portLineSegments.Count is 0)
		{
			ClearPortIndicators();
			return;
		}

		EnsurePortIndicatorNode();
		_portMesh!.ClearSurfaces();
		_portMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
		for (var i = 0; i < _portLineSegments.Count; i++)
		{
			var (a, b, color) = _portLineSegments[i];
			_portMesh.SurfaceSetColor(color);
			_portMesh.SurfaceAddVertex(a);
			_portMesh.SurfaceAddVertex(b);
		}
		_portMesh.SurfaceEnd();
		_portMeshHasGeometry = true;
		_portIndicators!.Visible = true;
	}

	private void UpdateAlignmentFeedback(ToolRayHit hit, PlotHandle plot)
	{
		var target = ToolCommon.FindInHierarchy<AssetHandle>(hit.Collider);
		if (target is null || !IsInstanceValid(target) || !ToolCommon.IsHandleLocal(target))
		{
			ClearPortIndicators();
			return;
		}

		var targetPorts = MechanicalAlignment.GetPorts(target.AssetId);
		if (targetPorts.Count is 0)
		{
			ClearPortIndicators();
			return;
		}

		var targetId = target.GetInstanceId();
		var targetTransform = target.GlobalTransform;
		var worldPreview = plot.GridToWorld(_gridPosition, _placementRotation);
		if (_portCacheValid &&
		    _lastPortTargetId == targetId &&
		    _lastPortAssetId == AssetId &&
		    _lastPortTargetTransform.IsEqualApprox(targetTransform) &&
		    _lastPortPreviewTransform.IsEqualApprox(worldPreview) &&
		    _lastPortHitPosition.DistanceSquaredTo(hit.Position) < 1e-6f)
			return;

		LastAlignmentCheck = null;
		_portLineSegments.Clear();

		// Render ports on the aimed mechanical part
		for (var i = 0; i < targetPorts.Count; i++)
		{
			var tp = targetPorts[i];
			var wp = targetTransform * tp.LocalPosition;
			var wn = targetTransform.Basis * tp.LocalNormal;
			AddPortCross(wp, wn, MechanicalAlignment.GetPortColor(tp.Kind));
		}

		var previewPorts = MechanicalAlignment.GetPorts(AssetId);
		if (previewPorts.Count > 0)
		{
			var nearTarget = MechanicalAlignment.FindNearestPort(target.AssetId, targetTransform, hit.Position);
			if (nearTarget is not null)
			{
				var tpWorldPos = targetTransform * nearTarget.LocalPosition;
				var tpWorldNormal = (targetTransform.Basis * nearTarget.LocalNormal).Normalized();
				var nearSource = MechanicalAlignment.FindNearestPort(AssetId, worldPreview, tpWorldPos);
				if (nearSource is not null)
				{
					var spWorldPos = worldPreview * nearSource.LocalPosition;
					var spWorldNormal = (worldPreview.Basis * nearSource.LocalNormal).Normalized();
					var check = MechanicalAlignment.EvaluatePairing(
						AssetId, nearTarget, tpWorldPos, tpWorldNormal,
						nearSource, spWorldPos, spWorldNormal);
					LastAlignmentCheck = check;
					AddPortCross(spWorldPos, spWorldNormal, check.IndicatorColor, 0.16f);
				}
			}
		}

		CommitPortLines();
		_lastPortTargetId = targetId;
		_lastPortTargetTransform = targetTransform;
		_lastPortAssetId = AssetId;
		_lastPortPreviewTransform = worldPreview;
		_lastPortHitPosition = hit.Position;
		_portCacheValid = _portMeshHasGeometry;
	}
}
