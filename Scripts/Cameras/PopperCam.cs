using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Players;
using Godot;
using Serilog;
using MouseButton = Godot.MouseButton;

// ReSharper disable MemberCanBePrivate.Global

namespace EnsembleRoot.Scripts.Cameras;

[GlobalClass]
public partial class PopperCam : SpringArm3D
{
	internal const float MinMouseSensitivity = 1 / 16f;
	internal const float MaxMouseSensitivity = 16f;

	private const string Section = "camera";
	private const string MouseSensitivityKey = "mouse_sensitivity";

	private static readonly StringName OrbitAction = "camera_orbit";
	private static readonly StringName YawLeftAction = "camera_yaw_left";
	private static readonly StringName YawRightAction = "camera_yaw_right";
	private static readonly StringName DollyInAction = "camera_dolly_in";
	private static readonly StringName DollyOutAction = "camera_dolly_out";

	private bool _isCaptureSettling;
	private float _pitch;
	private float _targetLength;
	private float _viewportDiagonal;
	private float _yaw;
	private Vector3 _freeCamWorldPos;
	private Vector3 _smoothedFocusPos;
	private bool _focusInitialized;
	private bool _wasSeated;

	[Export] public Node3D Focus { get; set; } = null!;

	[Export] public Vector3 FirstPersonEyeOffset { get; set; } = new(0f, 0.50f, 0f);

	[Export] public Vector3 SeatedEyeOffset { get; set; } = new(0f, 0.45f, 0f);

	[Export] public float OrbitRatio { get; set; } = 2f;

	[Export(PropertyHint.Range, "0,90,radians_as_degrees")]
	public float PitchMinMax { get; set; } = float.DegreesToRadians(80f);

	[Export(PropertyHint.None, "radians_as_degrees,suffix:\u00b0/s")]
	public float YawRate { get; set; } = float.DegreesToRadians(90f);

	// "Dolly", not "zoom": zooming changes the FOV, while dollying moves the camera
	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:m")]
	public float DollyMin { get; set; } = 1.25f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:m")]
	public float DollyMax { get; set; } = 192f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider")]
	public float DollyStep { get; set; } = 8f;

	[Export] public float DollyRate { get; set; } = 96f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider")]
	public float DollySmoothingRate { get; set; } = 32f;

	internal PlayerHandle? Player { get; set; }

	/// <summary>Active camera perspective mode (defaults to FirstPerson).</summary>
	public CameraMode Mode { get; private set; } = CameraMode.FirstPerson;

	public static PopperCam? ActiveLocal { get; private set; }

	public event Action<CameraMode>? ModeChanged;

	/// <summary>Scales how far moving the mouse or touch look turns the camera, remembered across launches.</summary>
	internal static float MouseSensitivity
	{
		get => field is 0 ? field = RestoreMouseSensitivity() : field;
		set
		{
			field = float.IsFinite(value) ? Math.Clamp(value, MinMouseSensitivity, MaxMouseSensitivity) : 1f;
			UserData.SetValue(Section, MouseSensitivityKey, field);
		}
	}

	public override void _Ready()
	{
		ActiveLocal = this;
		_yaw = Rotation.Y;
		_pitch = Rotation.X;
		_targetLength = SpringLength;

		// Ensure anti-clipping SpringArm3D ignores the local player body
		if (Focus is CollisionObject3D body)
			AddExcludedObject(body.GetRid());

		RecalculateViewportDiagonal();
		GetViewport().SizeChanged += RecalculateViewportDiagonal;
	}

	public override void _ExitTree()
	{
		if (ReferenceEquals(ActiveLocal, this))
			ActiveLocal = null;

		if (Focus is CharacterController controller)
			controller.IsMovementPausedForFreeCam = false;

		GetViewport().SizeChanged -= RecalculateViewportDiagonal;
		ReleaseMouse();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationWMWindowFocusOut)
			ReleaseMouse();
	}

	/// <summary>Cycles through the allowed camera modes for the current player state.</summary>
	public CameraMode CycleMode()
	{
		var isSeated = Player?.Seat is not null;
		var canUseFreeCam = !isSeated && LocalPlot is not null && IsLocalPlotSpawned is false;
		var next = CameraModeHelper.NextMode(Mode, isSeated, canUseFreeCam);
		SetMode(next);
		return next;
	}

	/// <summary>Explicitly sets the camera mode, enforcing plot/permission rules for FreeBuild.</summary>
	public void SetMode(CameraMode mode)
	{
		var isSeated = Player?.Seat is not null;
		var canUseFreeCam = !isSeated && LocalPlot is not null && IsLocalPlotSpawned is false;

		if (mode is CameraMode.FreeBuild && !canUseFreeCam)
			mode = CameraMode.ThirdPerson;
		if (mode is CameraMode.VehicleChase && !isSeated)
			mode = CameraMode.ThirdPerson;

		if (Mode == mode)
			return;

		Mode = mode;
		if (Focus is CharacterController controller)
			controller.IsMovementPausedForFreeCam = mode is CameraMode.FreeBuild;

		switch (mode)
		{
			case CameraMode.FirstPerson:
				_targetLength = 0f;
				break;
			case CameraMode.ThirdPerson:
				_targetLength = CameraModeHelper.ThirdPersonDistance;
				break;
			case CameraMode.VehicleChase:
				_targetLength = CameraModeHelper.VehicleChaseDistance;
				break;
			case CameraMode.FreeBuild:
				_targetLength = 0f;
				_freeCamWorldPos = GlobalPosition + Vector3.Up * 1.2f;
				break;
		}

		ModeChanged?.Invoke(mode);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		// The release still counts while sunk, or the cursor would stay captured
		if (@event.IsActionReleased(OrbitAction))
		{
			ReleaseMouse();
			return;
		}

		if (InputSink.IsSunk)
			return;

		if (@event.IsActionPressed(OrbitAction))
			CaptureMouse();
		else
			switch (@event)
			{
				// Capturing warps the cursor to the center, which can arrive as one large motion event
				case InputEventMouseMotion when _isCaptureSettling:
					_isCaptureSettling = false;
					break;

				case InputEventMouseMotion motion when Input.IsActionPressed(OrbitAction):
					var radiansPerPixel = float.Tau * OrbitRatio * MouseSensitivity / _viewportDiagonal;
					_yaw -= motion.Relative.X * radiansPerPixel;
					_pitch = Math.Clamp(_pitch - motion.Relative.Y * radiansPerPixel, -PitchMinMax, PitchMinMax);
					break;

				case InputEventMouseButton { Pressed: true } button:
					// Precise scrolling (e.g., trackpads) sends many events with fractions of a notch; 0 is unsupported
					var notches = button.Factor > 0 ? button.Factor : 1;

					// ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
					switch (button.ButtonIndex)
					{
						case MouseButton.WheelUp:
							ApplyDollyDelta(-DollyStep * notches);
							break;

						case MouseButton.WheelDown:
							ApplyDollyDelta(DollyStep * notches);
							break;
					}

					break;
			}
	}

	public override void _PhysicsProcess(double delta)
	{
		var isSeated = Player?.Seat is not null;
		if (isSeated != _wasSeated)
		{
			_wasSeated = isSeated;
			if (isSeated && Mode is CameraMode.FreeBuild)
				SetMode(CameraMode.VehicleChase);
			else if (!isSeated && Mode is CameraMode.VehicleChase)
				SetMode(CameraMode.FirstPerson);
		}

		// If plot spawned or unowned while in FreeBuild, return safely to FirstPerson
		if (Mode is CameraMode.FreeBuild && (LocalPlot is null || IsLocalPlotSpawned is true))
			SetMode(CameraMode.FirstPerson);

		if (!InputSink.IsSunk)
		{
			var lookDelta = TouchInput.ConsumeLookDelta();
			if (lookDelta != Vector2.Zero)
			{
				var radiansPerPixel = float.Tau * OrbitRatio * MouseSensitivity / _viewportDiagonal;
				_yaw -= lookDelta.X * radiansPerPixel;
				_pitch = Math.Clamp(_pitch - lookDelta.Y * radiansPerPixel, -PitchMinMax, PitchMinMax);
			}

			var yawInput = GetAxis(YawLeftAction, YawRightAction);
			if (yawInput is not 0)
				_yaw -= yawInput * YawRate * (float)delta;

			var dollyInput = GetAxis(DollyInAction, DollyOutAction);
			if (dollyInput is not 0)
				ApplyDollyDelta(dollyInput * DollyRate * (float)delta);
		}
		else
			TouchInput.ConsumeLookDelta();

		_yaw = Mathf.Wrap(_yaw, -float.Pi, float.Pi);

		// VehicleChase smoothly aligns yaw behind the seat's configured forward direction (never flips 180 deg when reversing)
		if (Mode is CameraMode.VehicleChase && Player?.Seat is { } seat && !InputSink.IsSunk)
		{
			var forward = seat.GetForwardWorld();
			if (forward.LengthSquared() > 0.01f)
			{
				var seatYaw = MathF.Atan2(-forward.X, -forward.Z);
				_yaw = Mathf.LerpAngle(_yaw, seatYaw, Smoothing.GetWeight(4.0f, delta));
			}
		}

		var follow = Mode == CameraMode.VehicleChase && Player is { } rider
			? Math.Clamp((rider.Velocity.Length() - 4f) * .085f, 0f, 2.4f) : 0f;
		SpringLength = float.Lerp(SpringLength, _targetLength + follow,
			Smoothing.GetWeight(Mode == CameraMode.VehicleChase ? 7f : DollySmoothingRate, delta));

		if (Mode is CameraMode.FreeBuild)
		{
			UpdateFreeBuildPosition(delta);
			GlobalPosition = _freeCamWorldPos;
			Rotation = Rotation with { X = _pitch, Y = _yaw };
			return;
		}

		var crouchEyeOffset = Focus is CharacterController cc
			? new Vector3(0f, cc.CurrentEyeOffsetY, 0f)
			: FirstPersonEyeOffset;

		var targetEyeOffset = SpringLength <= 0.1f
			? isSeated
				? Focus.GlobalBasis * SeatedEyeOffset
				: crouchEyeOffset
			: isSeated
				? new Vector3(0f, 1.15f, 0f)
				: new Vector3(0f, crouchEyeOffset.Y * 0.4f + 0.35f, 0f);

		var desiredFocusPos = Focus.GlobalPosition + targetEyeOffset;

		// Smooth vehicle chase anchor to prevent high-frequency suspension jitter
		if (Mode is CameraMode.VehicleChase)
		{
			if (!_focusInitialized)
			{
				_smoothedFocusPos = desiredFocusPos;
				_focusInitialized = true;
			}
			else
			{
				_smoothedFocusPos = _smoothedFocusPos.Lerp(desiredFocusPos, Smoothing.GetWeight(12f, delta));
			}

			GlobalPosition = _smoothedFocusPos;
		}
		else
		{
			_smoothedFocusPos = desiredFocusPos;
			_focusInitialized = true;
			GlobalPosition = desiredFocusPos;
		}

		Rotation = Rotation with { X = _pitch, Y = _yaw };
	}

	private void UpdateFreeBuildPosition(double delta)
	{
		if (!InputSink.IsSunk)
		{
			var moveInput = Input.GetVector("character_move_left", "character_move_right",
				"character_move_forward", "character_move_backward");
			if (TouchInput.MoveVector != Vector2.Zero)
			{
				moveInput += TouchInput.MoveVector;
				if (moveInput.LengthSquared() > 1f)
					moveInput = moveInput.Normalized();
			}

			var vertical = 0f;
			if (Input.IsActionPressed("character_jump") || TouchInput.JumpPressed)
				vertical += 1f;
			if (Input.IsPhysicalKeyPressed(Key.Ctrl) || TouchInput.CrouchToggled)
				vertical -= 1f;

			var basis = new Basis(Quaternion.FromEuler(new Vector3(_pitch, _yaw, 0f)));
			var moveWorld = basis.X * moveInput.X + basis.Z * moveInput.Y + Vector3.Up * vertical;
			if (moveWorld.LengthSquared() > 1f)
				moveWorld = moveWorld.Normalized();

			var next = _freeCamWorldPos + moveWorld * CameraModeHelper.FreeBuildMoveSpeed * (float)delta;
			if (moveWorld.LengthSquared() > .0001f && GetWorld3D()?.DirectSpaceState is { } space)
			{
				var query = PhysicsRayQueryParameters3D.Create(_freeCamWorldPos, next,
					PhysicsLayers.World | PhysicsLayers.StaticInstances | PhysicsLayers.DynamicInstances);
				var hit = space.IntersectRay(query);
				if (hit.TryGetValue("position", out var impact))
					next = _freeCamWorldPos + moveWorld.Normalized() * MathF.Max(0, _freeCamWorldPos.DistanceTo(impact.AsVector3()) - .1f);
			}
			_freeCamWorldPos = next;
		}

		// Strictly clamp FreeBuild camera inside local plot boundary cuboid
		if (LocalPlot is { } plot && GPlotManager.GetHandle(plot.Id) is { } handle)
		{
			var localPos = handle.BoundaryTransform.AffineInverse() * _freeCamWorldPos;
			var clampedLocal = CameraModeHelper.ClampToBounds(localPos, handle.BoundarySize);
			_freeCamWorldPos = handle.BoundaryTransform * clampedLocal;
		}
	}

	private float GetAxis(StringName negative, StringName positive) => GetStrength(positive) - GetStrength(negative);

	private float GetStrength(StringName action) =>
		Player?.IsActionTaken(action) is true ? 0 : Input.GetActionStrength(action);

	private void ApplyDollyDelta(float delta)
	{
		if (Mode is CameraMode.FreeBuild)
			return;

		var minLog = MathF.Log(DollyMin);
		var maxLog = MathF.Log(DollyMax);
		var scale = (maxLog - minLog) / (DollyMax - DollyMin);

		var logLength = Math.Clamp(MathF.Log(MathF.Max(_targetLength, DollyMin)) + delta * scale, minLog, maxLog);

		var length = MathF.Exp(logLength);
		_targetLength = delta < 0 && length <= DollyMin ? 0 : length;

		if (_targetLength <= 0.1f && Mode is not CameraMode.FirstPerson)
			Mode = CameraMode.FirstPerson;
		else if (_targetLength > 0.1f && Mode is CameraMode.FirstPerson)
			Mode = Player?.Seat is not null ? CameraMode.VehicleChase : CameraMode.ThirdPerson;
	}

	// The user data file is hand-editable, so it's clamped
	private static float RestoreMouseSensitivity()
	{
		var sensitivity = UserData.GetValue(Section, MouseSensitivityKey, 1f).AsSingle();
		return float.IsFinite(sensitivity) ? Math.Clamp(sensitivity, MinMouseSensitivity, MaxMouseSensitivity) : 1;
	}

	private void RecalculateViewportDiagonal()
	{
		var size = GetViewport().GetVisibleRect().Size;
		_viewportDiagonal = MathF.Max(size.Length(), 1);
	}

	private void CaptureMouse()
	{
		if (Pointer.IsCaptured)
			return;

		Pointer.Capture(GetViewport());
		_isCaptureSettling = true;

		Log.Verbose("Captured mouse at {$Position}", Pointer.GetPosition(GetViewport()));
	}

	private void ReleaseMouse()
	{
		if (!Pointer.IsCaptured)
			return;

		Pointer.Release();
		_isCaptureSettling = false;

		Log.Verbose("Released mouse");
	}
}
