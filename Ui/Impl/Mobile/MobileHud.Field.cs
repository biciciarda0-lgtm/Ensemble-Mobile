using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.Sessions.Actions;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private PlotHandle? _releaseRequested, _editRequested, _awaitingField;
	private int? _requestedSeat, _editEpoch;
	private ulong _fieldDeadline;
	private bool _awaitingLive;
	private EnsembleRoot.Scripts.Assets.AssetHandle? _lastDrivenSeat;
	private ulong _seatSeenAt;

	private bool BuildMember => IsPlotOwner is true ||
		(PlayerManager.Instance?.LocalHandle is { } member && ToolCommon.LocalHandle?.CanEdit(member.Id) == true);
	private bool CanStartBuild => GSessionManager.IsActive && BuildMember && LocalPlot != null && !IsLocalPlayerSeated();
	private Action? _pendingBuild;
	private int? _buildTarget;
	private ulong _idleReleaseAt;
	private int _waitPreview;

	private void RequestGarage()
	{
		if (!PrepareBuild(RequestGarage)) _garageRequested = true;
	}

	// Defer a tool gesture across the server confirmation and the first static preview.
	private bool PrepareBuild(Action action)
	{
		if (_awaitingField != null || _editRequested != null || _pendingBuild != null) return true;
		_idleReleaseAt = Time.GetTicksMsec() + 6000;
		if (IsLocalPlotSpawned is not true) return false;
		if (!CanStartBuild || ToolCommon.LocalHandle is not { } plot) return true;
		_pendingBuild = action;
		_editRequested = plot;
		_editEpoch = plot.SimulationEpoch;
		_releaseRequested = null;
		return true;
	}

	private void ShowFieldError(string message)
	{
		SetWorldMenuVisible(true);
		if (_worldStatusLabel != null) _worldStatusLabel.Text = message;
	}

	private void CancelFieldRequest()
	{
		_releaseRequested = _editRequested = _awaitingField = null;
		_requestedSeat = _editEpoch = null;
		_pendingBuild = null;
		_buildTarget = null;
		_waitPreview = 0;
		_idleReleaseAt = 0;
	}

	// The HUD never writes physics bodies or uses the old reset-to-garage path.
	// Wait for the confirmed transition before resolving a rebuilt seat by ID.
	private void FieldPhysics()
	{
		if (_joinTarget)
		{
			_joinTarget = false;
			if (!IsLocalPlayerSeated() && AimAtInteractivePart() is { } part && !ToolCommon.IsHandleLocal(part))
				new SetPlotAction(part.Plot.Id, true).Submit();
		}
		if (PlayerManager.Instance?.LocalHandle?.Seat?.Handle is { } seatHandle && ToolCommon.IsHandleLocal(seatHandle))
		{
			_lastDrivenSeat = seatHandle;
			_seatSeenAt = Time.GetTicksMsec();
		}
		if (_waitPreview > 0 && --_waitPreview == 0)
		{
			var gesture = _pendingBuild;
			_pendingBuild = null;
			if (CanEditWorkshop && (_buildTarget == null || AimAtInteractivePart() is { } aimed &&
			    aimed.InstanceId == _buildTarget && ToolCommon.IsHandleLocal(aimed))) gesture?.Invoke();
			_buildTarget = null;
		}
		if (IsPlotOwner is true && CanEditWorkshop && ToolCommon.LocalHandle is { } editing &&
		    editing.LastBuildActivity != 0 && PlotHandle.IsStreaming)
		{
			_idleReleaseAt = Math.Max(_idleReleaseAt, editing.LastBuildActivity + 6000);
			editing.LastBuildActivity = 0;
		}
		if (_idleReleaseAt != 0 && Time.GetTicksMsec() >= _idleReleaseAt && IsPlotOwner is true && CanEditWorkshop &&
		    _workshopMode.Length == 0 && _garage?.Visible != true && !PanelOpen && !_loading && !_worldLoadInFlight &&
		    _queuedVehicle == null && _pendingBuild == null && _awaitingField == null && LocalPlot is { Instances.Count: > 0 })
		{
			_idleReleaseAt = 0;
			_releaseRequested = ToolCommon.LocalHandle;
		}
		var plot = _awaitingField ?? _editRequested ?? _releaseRequested;
		if (plot is null) return;
		if (!IsInstanceValid(plot) || !ReferenceEquals(ToolCommon.LocalHandle, plot) ||
		    (!BuildMember || (IsPlotOwner is not true && _editRequested == null && (_awaitingField == null || _awaitingLive))) || IsLocalPlayerSeated())
		{
			CancelFieldRequest();
			return;
		}
		if (_awaitingField == null)
		{
			if (_editRequested != null && _editEpoch != plot.SimulationEpoch)
			{
				CancelFieldRequest();
				ShowFieldError(L("Araç durumu değişti. Tekrar seç.", "Simulation changed. Select again."));
				return;
			}
			if (_loading || _queuedVehicle != null) return;
			lock (PendingPlacementsLock)
				if (_pendingPlacements.Count > 0) return;
			_awaitingLive = _editRequested == null;
			if (IsLocalPlotSpawned is null || IsLocalPlotSpawned == _awaitingLive || LocalPlot is not { Instances.Count: > 0 })
			{
				CancelFieldRequest();
				return;
			}
			_releaseRequested = _editRequested = null;
			_awaitingField = plot;
			_fieldDeadline = Time.GetTicksMsec() + 5000;
			if (!_awaitingLive && AimAtInteractivePart() is { IsLive: true } hit && ToolCommon.IsHandleLocal(hit))
				_buildTarget = hit.InstanceId;
			if (_awaitingLive) new SetPlotSpawnedAction(true).Submit();
			else if (!PlotHandle.IsStreaming)
			{
				var target = AimAtInteractivePart();
				if (target == null && Time.GetTicksMsec() - _seatSeenAt < 3000 &&
				    IsInstanceValid(_lastDrivenSeat) && _lastDrivenSeat is { IsLive: true } recent &&
				    !recent.IsQueuedForDeletion() && ToolCommon.IsHandleLocal(recent) &&
				    PlayerManager.Instance?.LocalHandle is { } local && local.Body.GlobalPosition.DistanceSquaredTo(recent.GlobalPosition) < 25)
					target = recent;
				_lastDrivenSeat = null;
				var selected = target != null && target.IsLive && ToolCommon.IsHandleLocal(target)
					? (int?)target.InstanceId : null;
				if (!plot.TryEditLocalGroup(selected))
				{
					CancelFieldRequest();
					ShowFieldError(L("Aracı durdur ve çakışmaları kontrol et.", "Stop the vehicle and check clearance."));
				}
			}
			else new ParkPlotAction(plot.Id, plot.SimulationEpoch).Submit();
			return;
		}
		if (Time.GetTicksMsec() >= _fieldDeadline)
		{
			CancelFieldRequest();
			ShowFieldError(L("Alan yanıt vermedi.", "Plot response timed out."));
			return;
		}
		if (IsLocalPlotSpawned != _awaitingLive ||
		    (_awaitingLive && plot.Creation == null) ||
		    (!_awaitingLive && plot.Creation != null && !plot.HasRetainedField))
		{
			if (!_awaitingLive && _editEpoch is int epoch && plot.SimulationEpoch != epoch)
			{
				CancelFieldRequest();
				ShowFieldError(L("Araç durumu değişti. Tekrar seç.", "Simulation changed. Select again."));
			}
			return;
		}
		var seatId = _requestedSeat;
		var pending = _pendingBuild;
		var targetId = _buildTarget;
		CancelFieldRequest();
		if (!_awaitingLive && pending != null)
		{
			_pendingBuild = pending;
			_buildTarget = targetId;
			_waitPreview = 3;
			_idleReleaseAt = Time.GetTicksMsec() + 6000;
			if (_hotbarAssetIds[_selectedHotbarSlot] is >= 0 and not 200 && !GToolManager.IsEnabled<ConstructTool>())
			{
				GToolManager.Construct.SetAsset(_hotbarAssetIds[_selectedHotbarSlot]);
				GToolManager.Toggle<ConstructTool>();
			}
		}
		ClearContextInteract();
		if (_awaitingLive && seatId is int id && plot.Creation?.GetSeat(id) is { Occupant: null } seat &&
		    PlayerManager.Instance?.LocalHandle is { Seat: null, CanSit: true } player &&
		    player.Body.GlobalPosition.DistanceSquaredTo(seat.Handle.GlobalPosition) <= 4f)
			new SetSeatAction(plot.Id, id).Submit();
	}
}
