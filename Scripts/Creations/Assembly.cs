using System.Globalization;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Assets.Materials;
using Godot;
using EnsembleRoot.Scripts.Assets.Wheels;
using EnsembleRoot.Scripts.World;

namespace EnsembleRoot.Scripts.Creations;

/// <summary>
///     The rigid body of a group of welded pieces (an instance's own colliders, or one of its <see cref="AssetPiece" />
///     children). Each piece's colliders become shapes of this body, while the piece's own body rides along as a
///     child, out of the physics space.
/// </summary>
public partial class Assembly : RigidBody3D
{
	private readonly OwnershipFlag _holds = new();
	private readonly List<CollisionObject3D> _pieces = [];

	private float _bounce = float.PositiveInfinity;
	private Aabb? _bounds;
	private float _frictionMoment;
	private float _tireFriction;
	private float _mass;
	private Vector3 _massMoment;

	/// <summary>The group's index in weld order, which every peer derives alike.</summary>
	internal int ControlGroup { get; set; }

	public int Id { get; init; }

	public LiveCreation Creation { get; init; } = null!;

	/// <summary>The bounds of the pieces' colliders, in the body's space, once built.</summary>
	public Aabb Bounds { get; private set; }

	internal float TireRadius { get; private set; }

	public bool IsKilled { get; private set; }

	/// <summary>How many times the inertia its shapes give it the body gets, once it simulates.</summary>
	internal float InertiaScale { get; set; } = 1f;

	/// <summary>The body's inertia in its own space, or zero until <see cref="TryReadInertia" /> has read it.</summary>
	internal Basis LocalInertia { get; private set; }

	// A massless body stays frozen
	internal bool HasMass => _mass > 0;

	internal bool IsFree => IsSimulated && HasMass && !IsKilled && !_holds.IsSet;

	// Frozen bodies never count as asleep, and killed ones never move again
	internal bool IsAtRest => IsKilled || Sleeping || Freeze;

	/// <summary>
	///     Whether this peer simulates the body; otherwise it's a proxy, frozen as kinematic and moved by received
	///     state, so characters still collide with and stand on it. A massless body stays frozen either way.
	/// </summary>
	public bool IsSimulated
	{
		get;
		internal set
		{
			field = value;
			FreezeMode = value ? FreezeModeEnum.Static : FreezeModeEnum.Kinematic;
			UpdateFreeze();

			if (!value)
				ProxyTransform = GlobalTransform;
		}
	}

	public void SetHeld(object holder, bool isHeld)
	{
		if (isHeld)
			_holds.Acquire(holder);
		else
			_holds.Release(holder);

		UpdateFreeze();
	}

	/// <summary>
	///     Adopts a piece's body as a child, registers the piece's colliders as shapes, and weighs it into the body. A
	///     query-only piece adds no shapes, so nothing collides with it, as layers are per body rather than per shape.
	///     The body is a handle for piece 0, placed at <paramref name="handleTransform" /> (in this body's space), or
	///     else an <see cref="AssetPiece" />, placed where it sits relative to that handle.
	/// </summary>
	/// <remarks>
	///     Best done before entering the tree, so the body enters the physics space with all of its shapes at once.
	/// </remarks>
	internal void AddPiece(
		CollisionObject3D body, Transform3D handleTransform, int assetId, int piece, AssetMaterial? material,
		float wheelGrip = 1f)
	{
		var transform = piece is 0 ? handleTransform : handleTransform * body.Transform;

		// A piece leaves its asset's scene, whose root would stay its owner (owners only matter for saving scenes)
		body.GetParent()?.RemoveChild(body);
		body.Owner = null;
		body.Transform = transform;
		AddChild(body);

		if (body.CollisionLayer is not PhysicsLayers.QueryOnly)
			foreach (var (shape, colliderTransform) in GAssetManager.GetColliders(assetId, piece))
			{
				var owner = CreateShapeOwner(body);

				ShapeOwnerAddShape(owner, shape);
				ShapeOwnerSetTransform(owner, handleTransform * colliderTransform);
			}

		foreach (var bounds in GAssetManager.GetColliderBounds(assetId, piece))
			_bounds = _bounds?.Merge(handleTransform * bounds) ?? handleTransform * bounds;

		var (mass, centerOfMass) = GAssetManager.GetMass(assetId, piece, material);

		_mass += mass;
		_massMoment += handleTransform * centerOfMass * mass;
		var baseFriction = material?.Friction ?? AssetMaterial.DefaultFriction;
		if (EnsembleRoot.Scripts.Assets.Wheels.WheelCatalog.GetByAssetId(assetId) is { } tire)
		{
			MaxContactsReported = 6;
			_roadTire |= tire.Archetype is WheelArchetype.StandardCar or WheelArchetype.SportCar
				or WheelArchetype.DualTire or WheelArchetype.Kart;
			TireRadius = MathF.Max(TireRadius, tire.Radius);
			SetMeta("tire_radius", TireRadius);
			baseFriction = EnsembleRoot.Scripts.Assets.Wheels.WheelCatalog.GetFrictionForAsset(assetId, wheelGrip);
			_tireFriction = MathF.Max(_tireFriction, baseFriction);
		}
		_frictionMoment += baseFriction * mass;
		_bounce = MathF.Min(_bounce, material?.Bounce ?? AssetMaterial.DefaultBounce);
		_pieces.Add(body);
	}

	/// <summary>
	///     Gives the body its pieces' mass, mass-weighted friction, and lowest bounce, and moves its origin onto the
	///     center of mass, so its position and streamed velocities describe the same point it rotates about. It stays
	///     frozen until <see cref="IsSimulated" /> is set.
	/// </summary>
	/// <remarks>Best done before entering the tree, like <see cref="AddPiece" />.</remarks>
	internal void Build()
	{
		var center = _mass > 0 ? _massMoment / _mass : Vector3.Zero;

		if (_bounds is { } bounds)
			Bounds = bounds with { Position = bounds.Position - center };

		if (!HasMass)
			return;

		foreach (var body in _pieces)
			body.Transform = body.Transform.Translated(-center);

		foreach (var owner in GetShapeOwners())
			ShapeOwnerSetTransform((uint)owner, ShapeOwnerGetTransform((uint)owner).Translated(-center));

		Transform = Transform.TranslatedLocal(center);

		var friction = _tireFriction > 0f ? _tireFriction : _frictionMoment / _mass;

		Mass = _mass;
		CenterOfMassMode = CenterOfMassModeEnum.Custom;
		CenterOfMass = Vector3.Zero;

		// Godot's defaults (friction 1, bounce 0), not the asset materials', need no material of their own
		if (TireRadius > 0 || friction is not 1f || _bounce is not 0f)
			PhysicsMaterialOverride = new PhysicsMaterial { Friction = friction, Bounce = _bounce };
	}

	private static readonly StringName TerrainKey = "terrain610";
	private static readonly StringName SurfaceAt = "tire_surface";
	private bool _roadTire;
	private int _lastSurface = -1;
	internal int ContactMaterial => _lastSurface;
	private ulong _groundId;
	private Vector2I _cell;
	private Vector3 _previousSpeed;
	private static ulong _nextImpact;

	internal void UpdateTireContact()
	{
		if (TireRadius <= 0 || !IsFree || Sleeping || PhysicsMaterialOverride is not { } material) return;
		var state = PhysicsServer3D.BodyGetDirectState(GetRid());
		if (state == null) return;
		var velocity = state.LinearVelocity;
		var drop = _previousSpeed.Length() - velocity.Length();
		var now = Engine.GetPhysicsFrames();
		var trace = now >= _nextImpact && _previousSpeed.LengthSquared() > 100 &&
			(drop > 1.5f || MathF.Abs(velocity.Y - _previousSpeed.Y) > 2.5f);
		_previousSpeed = velocity;
		var best = 0f;
		var contact = -1;
		var strongest = -1;
		var impulse = -1f;
		var contacts = state.GetContactCount();
		for (var i = 0; i < contacts; i++)
		{
			var up = state.GetContactLocalNormal(i).Y;
			if (up > best) { best = up; contact = i; }
			if (!trace) continue;
			var magnitude = state.GetContactImpulse(i).Length();
			if (magnitude > impulse) { impulse = magnitude; strongest = i; }
		}
		var surface = -1;
		if (contact >= 0 && state.GetContactColliderObject(contact) is StaticBody3D ground)
		{
			var id = ground.GetInstanceId();
			var point = state.GetContactColliderPosition(contact);
			var cell = new Vector2I(Mathf.FloorToInt(point.X * 2), Mathf.FloorToInt(point.Z * 2));
			if (id == _groundId && cell == _cell) surface = _lastSurface;
			else
			{
				_groundId = id;
				_cell = cell;
				if (ground.HasMeta(TerrainKey) && ground.GetMeta(TerrainKey).AsGodotObject() is Node world)
					surface = world.Call(SurfaceAt, point).AsInt32();
			}
		}
		else _groundId = 0;
		if (strongest >= 0)
		{
			_nextImpact = now + (ulong)Engine.PhysicsTicksPerSecond / 4;
			var hit = state.GetContactColliderObject(strongest) as Node;
			var point = state.GetContactColliderPosition(strongest);
			var normal = state.GetContactLocalNormal(strongest);
			var shape = state.GetContactColliderShape(strongest);
			var detail = string.Create(CultureInfo.InvariantCulture,
				$"tick={now} p={point} n={normal} shape={shape} impulse={impulse:F2} mean_N={impulse * Engine.PhysicsTicksPerSecond:F1} dv={drop:F2} surface={surface} body={hit?.Name}");
			GD.Print("CONTACT610 ", detail);
			EnsembleRoot.Common.Diagnostics.PerfTelemetryRecorder.Shared.RecordWarning("wheel", detail);
			if (hit != null && hit.HasMeta(TerrainKey) && hit.GetMeta(TerrainKey).AsGodotObject() is Node terrain)
				terrain.Call("trace_contact", point, normal, detail);
		}
		if (_lastSurface == surface) return;
		_lastSurface = surface;
		// One static body welds the seams. Apply the former surface factor at the tire.
		var factor = surface switch { 0 => 1.05f, 1 => 1.1f, 2 => .78f, 3 => .6f, 4 => .48f, 5 => .88f, 6 => .42f, 7 => .45f, 9 => .49f, 10 => .71f, _ => 1f };
		var grip = surface == 2 && _roadTire ? MathF.Min(WheelCatalog.MaxGrip, _tireFriction * 1.25f) : _tireFriction;
		material.Friction = grip * factor;
	}

	/// <summary>Takes the pieces' own bodies out of the physics space, leaving only this body's shapes.</summary>
	/// <remarks>The assembly must be in the tree, so the pieces' bodies have entered the space they leave.</remarks>
	internal void Assemble()
	{
		foreach (var body in _pieces)
			PhysicsServer3D.BodySetSpace(body.GetRid(), default);
	}

	/// <summary>
	///     Reads the inertia Jolt computed from the body's shapes, and if <see cref="InertiaScale" /> raises it, gives
	///     the body that many times the largest of it, about every axis alike, as Godot can't take the principal axes
	///     Jolt computed it about. Jolt's state is only readable while the body simulates, during physics processing.
	/// </summary>
	/// <returns>Whether it did, or never will (a killed or massless body).</returns>
	internal bool TryReadInertia()
	{
		if (IsKilled || !HasMass)
			return true;

		if (Freeze)
			return false;

		var state = PhysicsServer3D.BodyGetDirectState(GetRid());
		var inverse = state.InverseInertia;
		var smallest = MathF.Min(inverse.X, MathF.Min(inverse.Y, inverse.Z));

		if (smallest <= 0)
			return false;

		if (InertiaScale > 1)
		{
			Inertia = Vector3.One * (InertiaScale / smallest);
			LocalInertia = Basis.FromScale(Inertia);
		}
		else
		{
			var basis = state.Transform.Basis;
			LocalInertia = basis.Transposed() * state.InverseInertiaTensor.Inverse() * basis;
		}

		return true;
	}

	/// <summary>
	///     Switches the assembly off (out of the physics space, hidden), as only despawning frees a creation.
	/// </summary>
	public override void _ExitTree() => RestoreRigidBlocks();

	internal void Kill()
	{
		IsKilled = true;
		RestoreRigidBlocks();
		ProcessMode = ProcessModeEnum.Disabled;
		Visible = false;
	}

	private void UpdateFreeze() => Freeze = !IsSimulated || !HasMass || _holds.IsSet;

	public override string ToString() =>
		string.Create(
			CultureInfo.InvariantCulture,
			$"Assembly(id={Id}, pieces={_pieces.Count}, mass={Mass:F1}, sleeping={Sleeping}, killed={IsKilled})");
}
