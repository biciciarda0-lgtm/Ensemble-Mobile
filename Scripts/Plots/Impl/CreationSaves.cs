using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.Saving;

namespace EnsembleRoot.Scripts.Plots;

/// <summary>
///     Saved creations, as files in <see cref="CreationsDir" />: JSON when named *.json, binary otherwise, unless asked
///     for the other. Loading reads either, whatever the name. Saving over a file keeps the old one as a backup.
/// </summary>
public static class CreationSaves
{
	public const string BinaryExtension = ".ensb";

	private const string JsonExtension = ".json";
	private const string BackupSuffix = ".bak";

	// castle.ensb -> castle.bak.ensb, so the backup keeps its format's extension and loads like any save
	public static string GetBackupPath(string path) =>
		Path.ChangeExtension(path, null) + BackupSuffix + Path.GetExtension(path);

	/// <summary>
	///     Saves a plot's instances as they are now, returning how many, and the backup's path if a save was replaced.
	///     Key derivation and compression take a while, so they run off the main thread.
	/// </summary>
	public static async Task<(int Count, string? BackupPath)> SaveAsync(
		GdPlot plot, string path, SaveOptions options, SaveFormat? format, CancellationToken cancellationToken, bool useLivePose = false)
	{
		var serializer = SaveFile.GetSerializer(format ?? GetFormat(path));
		var data = CaptureData(plot, useLivePose);
		var backupPath = File.Exists(path) ? GetBackupPath(path) : null;

		await Task.Run(
			() =>
			{
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);

				var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
				try
				{
					serializer.Save(temporary, data, options);
					cancellationToken.ThrowIfCancellationRequested();
					if (backupPath is not null) File.Copy(path, backupPath, true);
					File.Move(temporary, path, true);
				}
				finally { File.Delete(temporary); }
			},
			cancellationToken).ConfigureAwait(false);

		return (data.Instances.Count, backupPath);
	}

	// Keep file format and identity stable. SaveConverter takes a synchronous value
	// snapshot, before the off-thread writer starts. Restore even on conversion failure.
	private static CreationSaveData CaptureData(GdPlot plot, bool useLivePose)
	{
		if (!useLivePose || PlotHandle.IsStreaming || (!plot.IsSpawned && GPlotManager.GetHandleOrNull(plot.Id)?.HasRetainedField != true))
			return SaveConverter.ToSaveData(plot.Instances.Source, GTimeProvider);
		if (GPlotManager.GetHandleOrNull(plot.Id) is not { } handle ||
		    !handle.TryGetParkedPoses(out var poses, saving: true))
			throw new InvalidDataException("Cannot capture current vehicle positions safely.");

		var original = poses.Select(p => plot.Instances.GetInstance(p.Id)!)
			.Select(item => (Item: item, Position: item.Position, Rotation: item.Rotation)).ToArray();
		try
		{
			// SetFieldPose updates plain core fields only. No events, scene changes or awaits.
			for (var i = 0; i < poses.Length; i++)
				original[i].Item.SetFieldPose(poses[i].Position, poses[i].Rotation);
			return SaveConverter.ToSaveData(plot.Instances.Source, GTimeProvider);
		}
		finally
		{
			foreach (var (item, position, rotation) in original)
				item.SetFieldPose(position, rotation);
		}
	}

	public static Task<CreationSaveData> LoadAsync(
		string path, string? password, CancellationToken cancellationToken) =>
		Task.Run(() => SaveFile.Load(path, new LoadOptions { Password = password }), cancellationToken);

	public static Task<SaveSummary> SummarizeAsync(string path, CancellationToken cancellationToken) =>
		Task.Run(() => SaveFile.Summarize(path), cancellationToken);

	private static SaveFormat GetFormat(string path) =>
		string.Equals(Path.GetExtension(path), JsonExtension, StringComparison.OrdinalIgnoreCase)
			? SaveFormat.Json
			: SaveFormat.Binary;

	/// <summary>Gets whether an exception comes from a bad file, password, or option, as opposed to a bug.</summary>
	public static bool IsSaveError(Exception exception) =>
		exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;
}
