using EnsembleRoot.Scripts.Players;
using Godot;

// ReSharper disable MemberCanBePrivate.Global

namespace EnsembleRoot.Scripts.Assets.Components;

/// <summary>
///     While live, a character touching <see cref="Area" /> sits at its origin. Sitting and leaving are only requested
///     through its events. Supports configurable vehicle forward direction (0=+Z, 1=+X, 2=-Z, 3=-X).
/// </summary>
[GlobalClass]
public partial class Seat : AssetComponent
{
	public const string ForwardDirectionKey = "forwardDirection";
	private const string HasControlsKey = "hasControls";

	private static long _sitCount;

	private Node3D? _forwardArrow;

	[Export] public Area3D Area { get; set; } = null!;

	public bool HasControls { get; private set; }
	internal void AsPassenger() => HasControls = false;

	/// <summary>0 = +Z (front), 1 = +X (right), 2 = -Z (back), 3 = -X (left) in seat local space.</summary>
	public int ForwardDirection { get; private set; }

	public PlayerHandle? Occupant
	{
		get;
		internal set
		{
			field = value;
			SitOrder = value is null ? 0 : ++_sitCount;
		}
	}

	// Alike on every peer, as every peer seats riders in the host's order
	internal long SitOrder { get; private set; }

	internal static event Action<Seat>? SitRequested;
	internal static event Action? LeaveRequested;

	// Build mode's and previews' seats never watch, and a live one starts in OnInitialized
	public override void _Ready()
	{
		Area.Monitoring = false;
		Area.BodyEntered += OnBodyEntered;
	}

	public override void _ExitTree()
	{
		Area.BodyEntered -= OnBodyEntered;
		if (Handle is not null)
			Handle.Instance.Properties.Changed -= OnPropertyChanged;
	}

	internal static void RequestLeave() => LeaveRequested?.Invoke();

	/// <summary>Returns the unit local-space forward vector for the given direction index (0-3).</summary>
	public static Vector3 DirectionToLocalVector(int index) => (Math.Abs(index) % 4) switch
	{
		1 => Vector3.Right,
		2 => Vector3.Forward,
		3 => Vector3.Left,
		_ => Vector3.Back
	};

	/// <summary>Returns the world-space forward direction configured on this seat.</summary>
	public Vector3 GetForwardWorld()
	{
		var local = DirectionToLocalVector(ForwardDirection);
		var world = Handle.GlobalBasis * local;
		world.Y = 0f;
		return world.LengthSquared() > 1e-6f ? world.Normalized() : Vector3.Back;
	}

	protected override void OnInitialized()
	{
		ReadForwardDirection();

		if (!Handle.IsLive)
		{
			Handle.Instance.Properties.Changed += OnPropertyChanged;
			EnsureForwardArrow();
			UpdateForwardArrow();
			return;
		}

		HasControls = Handle.AssetId switch
		{
			340 => true,
			341 => false,
			_ => Handle.Instance.Properties.GetValue(HasControlsKey).AsBool()
		};

		Area.CollisionLayer = 0;
		Area.CollisionMask = PhysicsLayers.Character;
		Area.Monitoring = true;
	}

	private void OnPropertyChanged(string key, Variant value)
	{
		if (key != ForwardDirectionKey)
			return;

		ReadForwardDirection();
		UpdateForwardArrow();
	}

	private void ReadForwardDirection()
	{
		var props = Handle.Instance.Properties;
		if (props.Source.All.ContainsKey(ForwardDirectionKey))
			ForwardDirection = ((int)props.GetValue(ForwardDirectionKey).AsInt64() % 4 + 4) % 4;
		else
			ForwardDirection = 0;
	}

	private void EnsureForwardArrow()
	{
		if (_forwardArrow is not null)
			return;

		var root = new Node3D { Name = "ForwardIndicator" };
		var mat = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			AlbedoColor = new Color(0.18f, 0.92f, 0.42f, 1f)
		};

		var shaft = new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(0.08f, 0.04f, 0.48f), Material = mat },
			Position = new Vector3(0f, 0.05f, 0.24f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		var tip = new MeshInstance3D
		{
			Mesh = new PrismMesh { Size = new Vector3(0.24f, 0.22f, 0.05f), Material = mat },
			Position = new Vector3(0f, 0.05f, 0.56f),
			Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};

		root.AddChild(shaft);
		root.AddChild(tip);
		Handle.AddChild(root);
		_forwardArrow = root;
	}

	private void UpdateForwardArrow()
	{
		if (_forwardArrow is null)
			return;

		_forwardArrow.Position = new Vector3(0f, 0.35f, 0f);
		_forwardArrow.Rotation = new Vector3(0f, -ForwardDirection * Mathf.Pi * 0.5f, 0f);
	}
	private void OnBodyEntered(Node3D body)
	{
		if (Occupant is null && GPlayerManager.LocalHandle is { CanSit: true } local && local.Body == body)
			SitRequested?.Invoke(this);
	}
}

