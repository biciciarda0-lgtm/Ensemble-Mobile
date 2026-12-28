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

	private string FieldButtonText() => IsLocalPlotSpawned is true
		? (PlotHandle.IsStreaming
			? L("Tüm araçları park et ve düzenle", "Park all vehicles and edit")
			: L("Nişan aldığını düzenle / yeni yapı", "Edit aimed vehicle / new build")) : L("Düzenlemeyi bitir", "Finish editing");

	private void ShowFieldError(string message)
	{
		SetWorldMenuVisible(true);
		if (_worldStatusLabel != null) _worldStatusLabel.Text = message;
	}

	private void CancelFieldRequest()
	{
		_releaseRequested = _editRequested = _awaitingField = null;
		_requestedSeat = _editEpoch = null;
	}

	private void RequestFieldMode()
	{
		if (_awaitingField != null || _loading || _queuedVehicle != null ||
		    IsPlotOwner is not true || IsLocalPlayerSeated() || ToolCommon.LocalHandle is not { } plot) return;
		if (IsLocalPlotSpawned is true)
		{
			_editRequested = plot;
			_editEpoch = plot.SimulationEpoch;
		}
		else if (LocalPlot is { Instances.Count: > 0 }) _releaseRequested = plot;
		else
		{
			ShowFieldError(L("Önce bir parça yerleştir.", "Place a part first."));
			return;
		}
		SetWorldMenuVisible(false);
	}

	// The HUD never writes physics bodies or uses the old reset-to-garage path.
	// Wait for the confirmed transition before resolving a rebuilt seat by ID.
	private void FieldPhysics()
	{
		if (PlayerManager.Instance?.LocalHandle?.Seat?.Handle is { } seatHandle && ToolCommon.IsHandleLocal(seatHandle))
		{
			_lastDrivenSeat = seatHandle;
			_seatSeenAt = Time.GetTicksMsec();
		}
		var plot = _awaitingField ?? _editRequested ?? _releaseRequested;
		if (plot is null) return;
		if (!IsInstanceValid(plot) || !ReferenceEquals(ToolCommon.LocalHandle, plot) ||
		    IsPlotOwner is not true || IsLocalPlayerSeated())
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
		CancelFieldRequest();
		ClearContextInteract();
		if (_awaitingLive && seatId is int id && plot.Creation?.GetSeat(id) is { Occupant: null } seat &&
		    PlayerManager.Instance?.LocalHandle is { Seat: null, CanSit: true } player &&
		    player.Body.GlobalPosition.DistanceSquaredTo(seat.Handle.GlobalPosition) <= 4f)
			new SetSeatAction(plot.Id, id).Submit();
	}
}
