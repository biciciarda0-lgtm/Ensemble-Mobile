using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Networking;
using EnsembleRoot.Scripts.Assets.Components;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Sessions;
using Godot;

namespace EnsembleRoot.Scripts.Plots;

public partial class PlotHandle
{
	// So a lost update heals, whether it was a press or a release
	private const double InputResendInterval = 1 / 4d;

	// A simulator lets go of the keys after this many missed updates, should a controller hang while still connected
	private const double InputTimeout = 4 * InputResendInterval;

	// Bounds what the host relays for a flooding controller, past any key press a player could make
	private const double InputRelaysPerSecond = 120d;

	private readonly TokenGate _inputRelayGate = new(InputRelaysPerSecond, GTimeProvider);

	internal PlayerHandle? GetController(int group)
	{
		if (Creation is not { } creation) return null;
		Seat? first = null;
		foreach (var seat in creation.Seats)
			if (seat is { HasControls: true, Occupant: { } rider } && seat.Handle.IsIntact &&
			    seat.Handle.Assembly?.ControlGroup == group && (rider.Occupancy.Plot == _plot.Source || GuestDriving) &&
			    (first == null || seat.SitOrder < first.SitOrder))
				first = seat;
		if (first != null) return first.Occupant;
		return _plot.Occupants.Owner is { } owner &&
		       GPlayerManager.GetHandleOrNull(owner.Player.Id) is { Seat: null } remote ? remote : null;
	}

	private PlayerHandle? RefreshDriver(LiveCreation creation, int group, LiveCreation.Drive drive)
	{
		var controller = GetController(group);
		var source = controller?.Seat is { } seat ? creation.Buses.GetValueOrDefault(seat.Handle) : -1;
		if (drive.Driver != controller || drive.Source != source)
		{
			drive.Clear();
			drive.Driver = controller;
			drive.Source = source;
		}
		return controller;
	}

	private void UpdateInput(double delta)
	{
		if (Creation is not { } creation) return;
		foreach (var (group, drive) in creation.Drives)
		{
			var driver = RefreshDriver(creation, group, drive);
			if (driver == null) continue;
			if (driver != GPlayerManager.LocalHandle)
			{
				drive.Heard += delta;
				if (drive.Heard >= InputTimeout) drive.Current = default;
				continue;
			}
			drive.Elapsed += delta;
			var input = driver.Seat != null ? InputState.Sample(creation.BoundKeys)
				: group == creation.RemoteGroup ? InputState.SampleRemote(creation.BoundKeys) : default;
			if (input == drive.Sent && (drive.Elapsed < InputResendInterval ||
			    (driver.Seat == null && group != creation.RemoteGroup && input.Mask == 0))) continue;
			drive.Sent = input;
			drive.Elapsed = 0;
			RouteInput(group, drive, input);
		}
	}

	private void RouteInput(int group, LiveCreation.Drive drive, InputState input)
	{
		if (IsSimulatedLocally)
		{
			drive.Current = input;
			if (drive.Resuming) drive.Previous = input;
			drive.Resuming = false;
			drive.Heard = 0;
		}
		else RpcId(GSessionManager.IsServer ? SimulatorPeerId : MultiplayerPeer.TargetPeerServer,
			MethodName.RpcReceiveInput, (long)input.Mask, group, (int)SimulationEpoch, drive.Source);
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered,
		TransferChannel = NetworkChannels.Input)]
	private void RpcReceiveInput(long mask, int group, int epoch, long source)
	{
		var sender = Multiplayer.GetRemoteSenderId();
		NetworkConditions.Receive(this, () =>
		{
			if (epoch != SimulationEpoch || Creation is not { } creation ||
			    !creation.Drives.TryGetValue(group, out var drive)) return;
			if (GSessionManager.IsServer)
			{
				if (!GSessionManager.IsPeerSynced(sender) || !_inputRelayGate.TryTake() ||
				    RefreshDriver(creation, group, drive) is not { } driver ||
				    GSessionManager.GetPeerByPlayerId(driver.Id)?.Id != sender) return;
			}
			else if (sender != HostPeerId || !IsSimulatedLocally || RefreshDriver(creation, group, drive) == null) return;
			if (source != drive.Source) return;
			if (source == -1 && mask != 0)
			{
				if (creation.RemoteGroup != group && creation.Drives.TryGetValue(creation.RemoteGroup, out var old) &&
				    old.Source == -1) RouteInput(creation.RemoteGroup, old, default);
				creation.RemoteGroup = group;
			}
			RouteInput(group, drive, new InputState((ulong)mask));
		});
	}
}
