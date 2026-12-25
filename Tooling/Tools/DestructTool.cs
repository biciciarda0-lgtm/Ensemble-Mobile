using EnsembleRoot.Common.Input;
using EnsembleRoot.GdCore.Assets;
using Godot;
using Serilog;

namespace EnsembleRoot.Tooling.Tools;

public partial class DestructTool : ToolBase
{
	public static readonly StringName ToggleAction = "tool_destruct_toggle";
	public static readonly Color Theme = Colors.Red;

	private readonly SelectionHighlights _highlights = new() { Name = "Highlights", Tint = Theme };

	public override Color ThemeColor => Theme;
	internal override bool UsesSelection => true;

	public override void _Ready() => AddChild(_highlights);

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!IsEnabled || InputSink.IsSunk || !ToolCommon.IsTriggerPressed(@event) || LocalPlot is not { } plot)
			return;

		TryRemoveHovered();
	}

	/// <summary>Removes the hovered/selected instance(s) using the plot's validated UndoRedo pipeline.</summary>
	public bool TryRemoveHovered()
	{
		if (!IsEnabled || LocalPlot is not { } plot)
			return false;

		var targets = Selector.Trigger(_highlights.HoveredId, Input.IsActionPressed(ToolCommon.SelectionToggleAction));
		var instances = targets.Select(plot.Instances.GetInstance).OfType<GdInstance>().ToArray();

		if (instances.Length is 0)
			return false;

		UndoRedo.Remove(instances);
		ToolCommon.PlaySound(ToolCommon.AffirmSound);
		_highlights.ClearHover();

		Log.Verbose("Submitted removal of {Count} instance(s)", instances.Length);
		return true;
	}

	/// <summary>
	///     Removes all instances located inside the grid rectangle between <paramref name="startGrid" />
	///     and <paramref name="endGrid" /> as a single undoable edit, capped at <see cref="BatchPlacementHelper.MaxBatchCount" />.
	/// </summary>
	public int TryBulkDelete(Vector3 startGrid, Vector3 endGrid, Vector3 planeNormal)
	{
		if (LocalPlot is not { } plot || IsLocalPlotSpawned is not false)
			return 0;

		var rect = BatchPlacementHelper.ComputeRectangle(startGrid, endGrid, planeNormal);
		var targetCells = rect.Cells;
		var toRemove = new List<GdInstance>(Math.Min(targetCells.Count, BatchPlacementHelper.MaxBatchCount));

		foreach (var raw in plot.Instances.Source.All)
		{
			var inst = GdInstance.From(raw);
			var pos = inst.Position;
			var matched = false;
			foreach (var cell in targetCells)
			{
				if (pos.DistanceSquaredTo(cell) <= 0.36f)
				{
					matched = true;
					break;
				}
			}

			if (!matched)
				continue;

			toRemove.Add(inst);
			if (toRemove.Count >= BatchPlacementHelper.MaxBatchCount)
				break;
		}

		if (toRemove.Count == 0)
			return 0;

		UndoRedo.Remove(toRemove);
		ToolCommon.PlaySound(ToolCommon.AffirmSound);
		_highlights.ClearHover();

		Log.Verbose("Submitted bulk removal of {Count} instance(s)", toRemove.Count);
		return toRemove.Count;
	}

	/// <summary>Removes every instance from the local plot, as one edit.</summary>
	public void ClearAll()
	{
		if (LocalPlot is not { } plot)
			return;

		// Read first, as a host applies its own actions at once
		var count = plot.Instances.Count;

		UndoRedo.Clear(plot.Instances);
		Log.Debug("Submitted clearing {Count} local plot instance(s)", count);
	}

	protected override void OnEnable() => _highlights.Attach(Selector, CanTarget);
	protected override void OnDisable() => _highlights.Detach();
}
