using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EnsembleRoot.Saving;

/// <summary>Typed, engine-agnostic property entry for lossless open-world save/load round-trips.</summary>
public sealed class OpenWorldPropertyValue
{
	public string Type { get; set; } = "string";
	public string Value { get; set; } = string.Empty;

	public static OpenWorldPropertyValue From(string type, string value) => new() { Type = type, Value = value };

	public static OpenWorldPropertyValue FromFloat(float v) =>
		new() { Type = "float", Value = v.ToString("R", CultureInfo.InvariantCulture) };

	public static OpenWorldPropertyValue FromDouble(double v) =>
		new() { Type = "double", Value = v.ToString("R", CultureInfo.InvariantCulture) };

	public static OpenWorldPropertyValue FromInt(int v) =>
		new() { Type = "int", Value = v.ToString(CultureInfo.InvariantCulture) };

	public static OpenWorldPropertyValue FromLong(long v) =>
		new() { Type = "long", Value = v.ToString(CultureInfo.InvariantCulture) };

	public static OpenWorldPropertyValue FromBool(bool v) =>
		new() { Type = "bool", Value = v ? "true" : "false" };

	public static OpenWorldPropertyValue FromString(string v) =>
		new() { Type = "string", Value = v };
}

/// <summary>Single serialized part inside an open-world structure entry.</summary>
public sealed class OpenWorldPartRecord
{
	public int AssetId { get; set; }
	public int SourceInstanceId { get; set; }
	public float[] LocalPosition { get; set; } = [0f, 0f, 0f];
	public float[] LocalRotation { get; set; } = [0f, 0f, 0f, 1f];
	/// <summary>All part properties (RPM, torque, gear ratios, servo/piston settings, paint, wires, controlBus, etc.).</summary>
	public Dictionary<string, OpenWorldPropertyValue> Properties { get; set; } = new(StringComparer.Ordinal);
	/// <summary>Legacy/raw seat control group JSON kept for backward compatibility.</summary>
	public string PropertiesJson { get; set; } = "{}";
}

/// <summary>Single independent vehicle/structure persisted inside an open-world save (.ensw.json).</summary>
public sealed class OpenWorldStructureRecord
{
	public string StructureId { get; set; } = string.Empty;
	public string OwnerPlayerId { get; set; } = string.Empty;
	public long ControlBus { get; set; }
	public int ZoneX { get; set; }
	public int ZoneZ { get; set; }
	public float[] WorldPosition { get; set; } = [0f, 0f, 0f];
	public float[] WorldRotation { get; set; } = [0f, 0f, 0f, 1f];
	public string ControlGroupsJson { get; set; } = string.Empty;
	public List<OpenWorldPartRecord> Parts { get; set; } = [];
}

/// <summary>
///     Open-world save document separated from single-vehicle .ensb files so existing .ensb saves
///     remain 100% untouched and backward compatible.
/// </summary>
public sealed class OpenWorldSaveData
{
	public int FormatVersion { get; set; } = 2;
	public long SavedAtUnixMs { get; set; }
	public List<OpenWorldStructureRecord> Structures { get; set; } = [];
}

/// <summary>
///     Atomic, thread-safe, crash-safe save/load helper for open-world documents (.ensw.json).
///     Writes to a unique .tmp file with fsync, validates readability, rotates the EXISTING file
///     to .bak ONLY if the existing primary file itself passes validation, then atomically replaces
///     the target. Corrupt primary files can NEVER destroy a healthy .bak backup.
/// </summary>
public static class OpenWorldSaveStore
{
	public const string Extension = ".ensw.json";
	private static readonly object IoLock = new();
	

	public static string GetBackupPath(string path) => path + ".bak";
	private static bool ValidVector(float[]? v, int size) =>
		v is not null && v.Length == size && v.All(float.IsFinite) &&
		(size != 4 || v.Sum(x => (double)x*x) is > 1e-10 and < 1e10);

	private static bool ValidWorld(OpenWorldSaveData? world) =>
		world is { FormatVersion: 1 or 2, Structures: not null } &&
		world.Structures.All(s => s is { Parts: not null } &&
			ValidVector(s.WorldPosition, 3) && ValidVector(s.WorldRotation, 4) &&
			s.Parts.All(p => p is { Properties: not null } &&
				ValidVector(p.LocalPosition, 3) && ValidVector(p.LocalRotation, 4) &&
				p.Properties.Values.All(v => v is { Type: not null, Value: not null })));

	public static bool SaveAtomic(string path, OpenWorldSaveData data, out string? error)
	{
		error = null;
		if (string.IsNullOrWhiteSpace(path))
		{
			error = "Save path is empty.";
			return false;
		}
		if (data is null || data.Structures is null)
		{
			error = "World save data is null.";
			return false;
		}

		var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
		var bakPath = GetBackupPath(path);
		lock (IoLock)
		{
			try
			{
				var dir = Path.GetDirectoryName(path);
				if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

				data.SavedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				var json = JsonSerializer.Serialize(data, OpenWorldJsonContext.Default.OpenWorldSaveData);
				var bytes = Encoding.UTF8.GetBytes(json);

				using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					fs.Write(bytes, 0, bytes.Length);
					fs.Flush(flushToDisk: true);
				}

				// Verify written temp file parses cleanly before touching primary or backup.
				if (!TryReadFileUnlocked(tmpPath, out _, out var tmpErr))
				{
					error = $"Written temp world save failed verification: {tmpErr}";
					return false;
				}

				// NEVER overwrite a healthy .bak with a corrupt or truncated primary file.
				var healthy = TryReadFileUnlocked(path, out _, out var previousError);
				if (previousError == "Newer world format. Preserve original file.")
				{
					error = previousError;
					return false;
				}
				if (healthy)
				{
					var bakTmp = $"{bakPath}.{Guid.NewGuid():N}.tmp";
					try
					{
						File.Copy(path, bakTmp, overwrite: true);
						File.Move(bakTmp, bakPath, overwrite: true);
					}
					catch
					{
						try { if (File.Exists(bakTmp)) File.Delete(bakTmp); } catch { }
						throw;
					}
				}

				File.Move(tmpPath, path, overwrite: true);
				return true;
			}
			catch (Exception ex)
			{
				error = $"World save failed: {ex.Message}";
				return false;
			}
			finally
			{
				try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
			}
		}
	}

	public static bool TryLoadWithBackupFallback(string path, out OpenWorldSaveData? data, out bool usedBackup, out string? error)
	{
		data = null;
		usedBackup = false;
		error = null;

		lock (IoLock)
		{
			if (TryReadFileUnlocked(path, out data, out var primaryErr))
				return true;

			var bakPath = GetBackupPath(path);
			if (TryReadFileUnlocked(bakPath, out data, out var bakErr))
			{
				usedBackup = true;
				error = $"Primary save corrupt ({primaryErr}); recovered from backup.";
				return true;
			}

			error = $"Failed to load world save ({primaryErr}) and backup ({bakErr}).";
			return false;
		}
	}

	private static bool TryReadFileUnlocked(string path, out OpenWorldSaveData? data, out string? error)
	{
		data = null;
		error = null;
		if (!File.Exists(path))
		{
			error = "File not found.";
			return false;
		}
		try
		{
			var raw = File.ReadAllText(path, Encoding.UTF8);
			if (string.IsNullOrWhiteSpace(raw))
			{
				error = "File is empty.";
				return false;
			}
			using var doc = JsonDocument.Parse(raw);
			var root = doc.RootElement;
			if (!root.TryGetProperty("FormatVersion", out var version))
				throw new JsonException("Missing world version.");
			if (version.GetInt32() > 2)
			{
				error = "Newer world format. Preserve original file.";
				return false;
			}
			if (!root.TryGetProperty("Structures", out var structures) || structures.ValueKind != JsonValueKind.Array)
				throw new JsonException("Incomplete world header.");
			foreach (var entry in structures.EnumerateArray())
				if (!entry.TryGetProperty("Parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
					throw new JsonException("Missing parts.");
			var parsed = JsonSerializer.Deserialize(raw, OpenWorldJsonContext.Default.OpenWorldSaveData);
			if (!ValidWorld(parsed))
			{
				error = "Invalid world save header.";
				return false;
			}
			data = parsed;
			return true;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}
}

[JsonSerializable(typeof(OpenWorldSaveData))]
internal sealed partial class OpenWorldJsonContext : JsonSerializerContext;
