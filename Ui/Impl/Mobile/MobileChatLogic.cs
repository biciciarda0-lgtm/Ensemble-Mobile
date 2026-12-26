using System.Text.RegularExpressions;
using EnsembleRoot.Common.Text;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>A single formatted message displayed in the mobile multiplayer chat drawer.</summary>
public sealed record MobileChatEntry(
	string SenderId,
	string SenderName,
	string Text,
	DateTime TimestampLocal,
	bool IsSystem)
{
	public string FormatTime() => TimestampLocal.ToString("HH:mm");
}

/// <summary>
///     Defensive chat sanitizer built on <see cref="ChatText.Sanitize" />: strips BBCode/formatting tags
///     and control characters while preserving Turkish characters and Unicode within 256 characters.
/// </summary>
public static partial class MobileChatSanitizer
{
	[GeneratedRegex(@"\[/?(url|img|color|bgcolor|font|font_size|b|i|u|s|code|center|right|left|table|cell|fade|wave|tornado|shake|pulse|rainbow)[^\]]*\]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
	private static partial Regex BbCodeRegex();

	public static string SanitizeMessage(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
		var stripped = BbCodeRegex().Replace(raw, string.Empty);
		return ChatText.Sanitize(stripped);
	}

	public static bool IsValidMessage(string? text) =>
		!string.IsNullOrEmpty(text) && text.Length <= ChatText.MaxLength && string.Equals(SanitizeMessage(text), text, StringComparison.Ordinal);
}

/// <summary>Per-sender sliding-window spam limiter (max 3 messages per 3 seconds).</summary>
public sealed class ChatRateLimiter(int maxMessages = 3, double windowSeconds = 3.0)
{
	private readonly Dictionary<string, Queue<double>> _history = new(StringComparer.Ordinal);

	public bool Allow(string senderId, double nowSeconds)
	{
		if (string.IsNullOrEmpty(senderId)) return false;
		if (!_history.TryGetValue(senderId, out var q))
		{
			q = new Queue<double>();
			_history[senderId] = q;
		}
		while (q.Count > 0 && nowSeconds - q.Peek() > windowSeconds)
			q.Dequeue();
		if (q.Count >= maxMessages)
			return false;
		q.Enqueue(nowSeconds);
		return true;
	}

	public void Remove(string senderId) => _history.Remove(senderId);

	public void Clear() => _history.Clear();
}

/// <summary>Host-controlled mute list for multiplayer chat.</summary>
public sealed class ChatMuteList
{
	private readonly HashSet<string> _muted = new(StringComparer.Ordinal);

	public bool IsMuted(string playerId) => !string.IsNullOrEmpty(playerId) && _muted.Contains(playerId);

	public bool Mute(string playerId) => !string.IsNullOrEmpty(playerId) && _muted.Add(playerId);

	public bool Unmute(string playerId) => _muted.Remove(playerId);

	public void Clear() => _muted.Clear();
}

/// <summary>Rolling 100-message session chat buffer with unread tracking.</summary>
public sealed class MobileChatHistory(int capacity = 100)
{
	private readonly Queue<MobileChatEntry> _entries = new();

	public int Capacity { get; } = Math.Max(1, capacity);
	public int UnreadCount { get; private set; }
	public IReadOnlyCollection<MobileChatEntry> Entries => _entries;

	public void Add(MobileChatEntry entry, bool panelOpen)
	{
		while (_entries.Count >= Capacity)
			_entries.Dequeue();
		_entries.Enqueue(entry);
		if (!panelOpen && !entry.IsSystem)
			UnreadCount++;
	}

	public void MarkAllRead() => UnreadCount = 0;

	public void Clear()
	{
		_entries.Clear();
		UnreadCount = 0;
	}

	public static string FormatJoinMessage(string playerName, bool turkish) =>
		turkish ? $"{playerName} sunucuya katıldı." : $"{playerName} joined the session.";

	public static string FormatLeaveMessage(string playerName, bool turkish) =>
		turkish ? $"{playerName} sunucudan ayrıldı." : $"{playerName} left the session.";
}
