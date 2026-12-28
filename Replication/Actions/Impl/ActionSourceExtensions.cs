using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.Sessions.Actions;

namespace EnsembleRoot.Replication.Actions;

internal static class ActionSourceExtensions
{
	extension(ActionSource source)
	{
		public GdOccupant? Occupant => GPlots.GetOccupant(source.PlayerId);
		public GdPlot? Plot => source.Occupant?.Plot;

		// Clients receive validated actions from the server, including grants predating their snapshot.
		public bool CanModify(GdPlot plot) => source.Owns(plot) ||
			(!GSessionManager.IsServer || GPlotManager.GetHandleOrNull(plot.Id)?.CanEdit(source.PlayerId) == true);

		public bool Owns(GdPlot plot) =>
			string.Equals(plot.Occupants.Owner?.Player.Id, source.PlayerId, StringComparison.Ordinal);
	}
}
