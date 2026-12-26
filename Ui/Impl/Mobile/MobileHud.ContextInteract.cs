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

		var hit = ToolCommon.CastCursorRay(GetViewport());
		var handle = ToolCommon.FindInHierarchy<AssetHandle>(hit?.Collider);
		if (handle is null || !IsInstanceValid(handle) || handle.IsQueuedForDeletion())
		{
			ClearContextInteract();
			return;
		}

		// Protect other players' builds from unauthorized tuning/use.
		var isLocal = ToolCommon.IsHandleLocal(handle);
		var propKeys = handle.Instance.Properties.Source.All.Keys.ToArray();
		var action = ContextualInteractionHelper.ResolveAction(handle.AssetId, propKeys);

		if (action == ContextActionKind.None)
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
				if (CanEditWorkshop && ToolCommon.IsHandleLocal(target))
					_garageRequested = true;
				break;
			case ContextActionKind.Use:
				if (CanEditWorkshop && ToolCommon.IsHandleLocal(target))
					SetWorkshopMode("lift");
				break;
			case ContextActionKind.Sit:
				// Hand off to normal seat interaction without creating a duplicate seating system.
				if (PlayerManager.Instance?.LocalHandle is { Seat: null, CanSit: true } player &&
				    target.IsLive && player.Body.GlobalPosition.DistanceTo(target.GlobalPosition) <= 2.0f &&
				    target.FindChild("Seat", recursive: true, owned: false) is EnsembleRoot.Scripts.Assets.Components.Seat seat)
				{
					new SetSeatAction(seat.Handle.Plot.Id, seat.Handle.InstanceId).Submit();
				}
				break;
		}
	}
}
