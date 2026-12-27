using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Sessions.Actions;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _contextButton;
	private double _contextTimer;
	private AssetHandle? _contextTarget;
	private ContextActionKind _contextAction;

	private void BuildContextInteract(Control parent)
	{
		_contextButton = MakeButton("AYARLA", 148, 54, AccentBg);
		_contextButton.Name = "ContextInteractButton";
		_contextButton.Visible = false;
		_contextButton.AnchorLeft = 0.5f;
		_contextButton.AnchorRight = 0.5f;
		_contextButton.AnchorTop = 0.5f;
		_contextButton.AnchorBottom = 0.5f;
		_contextButton.OffsetLeft = -74;
		_contextButton.OffsetRight = 74;
		_contextButton.OffsetTop = 36;
		_contextButton.OffsetBottom = 90;
		_contextButton.Pressed += OnContextInteractPressed;
		parent.AddChild(_contextButton);
	}

	private void ContextInteractTick(double delta)
	{
		if (_contextButton is null)
			return;

		// Hide immediately when in menus, driving, or garage overlay.
		if (PanelOpen || _driving == true || _garage?.Visible == true || _playLayer is not { Visible: true })
		{
			_contextButton.Visible = false;
			_contextTarget = null;
			_contextAction = ContextActionKind.None;
			return;
		}

		_contextTimer += delta;
		if (_contextTimer < 0.10)
			return;
		_contextTimer = 0;

		var handle = AimAtInteractivePart();
		if (handle is null || !IsInstanceValid(handle) || handle.IsQueuedForDeletion())
		{
			ClearContextInteract();
			return;
		}

		// Protect other players' builds from unauthorized tuning/use.
		var isLocal = ToolCommon.IsHandleLocal(handle);
		var propKeys = handle.Instance.Properties.Source.All.Keys.ToArray();
		var action = ContextualInteractionHelper.ResolveAction(handle.AssetId, propKeys);

		if (action == ContextActionKind.None || (action == ContextActionKind.Sit && !handle.IsLive && (!isLocal || !CanEditWorkshop)))
		{
			ClearContextInteract();
			return;
		}

		if (ContextualInteractionHelper.RequiresEditPermission(action) && (!isLocal || !CanEditWorkshop))
		{
			ClearContextInteract();
			return;
		}

		_contextTarget = handle;
		_contextAction = action;
		_contextButton.Text = ContextualInteractionHelper.GetLabel(action, MobileLanguage.IsTurkish);
		_contextButton.Visible = true;
		if (_toolsKey is not null && action == ContextActionKind.Tune)
			_toolsKey.Visible = false;
	}

	// Live colliders belong to a compound Assembly. Resolve the hit shape's
	// owner, not a different seat somewhere in the vehicle or behind a wall.
	private AssetHandle? AimAtInteractivePart()
	{
		var viewport = GetViewport();
		if (viewport.GetCamera3D() is not { } camera) return null;
		var point = viewport.GetVisibleRect().GetCenter();
		var from = camera.ProjectRayOrigin(point);
		using var query = PhysicsRayQueryParameters3D.Create(from, from + camera.ProjectRayNormal(point) * camera.Far,
			PhysicsLayers.World | PhysicsLayers.StaticInstances | PhysicsLayers.QueryOnly | PhysicsLayers.DynamicInstances);
		using var hit = camera.GetWorld3D().DirectSpaceState.IntersectRay(query);
		if (!hit.TryGetValue("collider", out var collider)) return null;
		var body = collider.AsGodotObject() as Node;
		if (body is EnsembleRoot.Scripts.Creations.Assembly assembly && hit.TryGetValue("shape", out var shape))
			body = assembly.ShapeOwnerGetOwner(assembly.ShapeFindOwner(shape.AsInt32())) as Node;
		return body is AssetPiece piece ? piece.Handle : ToolCommon.FindInHierarchy<AssetHandle>(body);
	}

	private void ClearContextInteract()
	{
		_contextTarget = null;
		_contextAction = ContextActionKind.None;
		if (_contextButton is not null)
			_contextButton.Visible = false;
	}

	private void OnContextInteractPressed()
	{
		if (_contextTarget is not { } target || !IsInstanceValid(target) || target.IsQueuedForDeletion())
		{
			ClearContextInteract();
			return;
		}

		switch (_contextAction)
		{
			case ContextActionKind.Tune:
				if (!target.IsLive && CanEditWorkshop && ToolCommon.IsHandleLocal(target))
					_garageRequested = true;
				break;
			case ContextActionKind.Use:
				if (!target.IsLive && CanEditWorkshop && ToolCommon.IsHandleLocal(target))
					SetWorkshopMode("lift");
				break;
			case ContextActionKind.Sit:
				if (!target.IsLive && _awaitingField == null && CanEditWorkshop && ToolCommon.IsHandleLocal(target) &&
				    PlayerManager.Instance?.LocalHandle is { Seat: null, CanSit: true } builder &&
				    builder.Body.GlobalPosition.DistanceSquaredTo(target.GlobalPosition) <= 4f)
				{
					_requestedSeat = target.InstanceId;
					_releaseRequested = target.Plot;
					break;
				}
				// Live seats always use the regular validated action.
				if (PlayerManager.Instance?.LocalHandle is { Seat: null, CanSit: true } player &&
				    target.IsLive && player.Body.GlobalPosition.DistanceTo(target.GlobalPosition) <= 2.0f &&
				    target.GetComponent<EnsembleRoot.Scripts.Assets.Components.Seat>() is { } seat)
				{
					new SetSeatAction(seat.Handle.Plot.Id, seat.Handle.InstanceId).Submit();
				}
				break;
		}
	}
}
