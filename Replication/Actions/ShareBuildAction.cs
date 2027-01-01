using System.Runtime.CompilerServices;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

// Session-only grant. Players joining later do not inherit an invitation.
public readonly record struct ShareBuildAction(int PlotId, bool Enable) : INetworkAction<ShareBuildAction>
{
	public static int TokenCost => 15;
	public Array<Variant> ToPayload() => [PlotId, Enable];
	public static ShareBuildAction FromPayload(Array<Variant> p) =>
		p.Count == 2 && p[0].VariantType == Variant.Type.Int && p[1].VariantType == Variant.Type.Bool
			? new(p[0].AsInt32(), p[1].AsBool()) : throw new ArgumentException();
	public ActionValidation Validate(ActionSource source) =>
		source.Plot is { } plot && plot.Id == PlotId && source.Owns(plot) &&
		GPlotManager.GetHandleOrNull(PlotId) != null ? Accept : Reject("Plot owner required.");

	public void Apply(ActionSource source) => GPlotManager.GetHandle(PlotId).ShareCurrentMembers(Enable);

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<ShareBuildAction>();
}

// Driving permission is independent of team editing and resets on owner change.
public readonly record struct GuestDrivingAction(int PlotId, bool Enable) : INetworkAction<GuestDrivingAction>
{
	public static int TokenCost => 15;
	public Array<Variant> ToPayload() => [PlotId, Enable];
	public static GuestDrivingAction FromPayload(Array<Variant> p) =>
		p.Count == 2 && p[0].VariantType == Variant.Type.Int && p[1].VariantType == Variant.Type.Bool
			? new(p[0].AsInt32(), p[1].AsBool()) : throw new ArgumentException();
	public ActionValidation Validate(ActionSource source) =>
		source.Plot is { } plot && plot.Id == PlotId && source.Owns(plot) &&
		GPlotManager.GetHandleOrNull(PlotId) != null ? Accept : Reject("Plot owner required.");

	public void Apply(ActionSource source) => GPlotManager.GetHandle(PlotId).GuestDriving = Enable;

	[ModuleInitializer]
	internal static void Register() => NetworkActionRegistry.Register<GuestDrivingAction>();
}
