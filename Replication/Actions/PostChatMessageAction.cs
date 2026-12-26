using System.Runtime.CompilerServices;
using EnsembleRoot.Common.Text;
using EnsembleRoot.Scripts.Chat;
using EnsembleRoot.Sessions.Actions;
using Godot;
using Godot.Collections;
using static EnsembleRoot.Sessions.Actions.ActionValidation;

namespace EnsembleRoot.Replication.Actions;

public readonly record struct PostChatMessageAction(string Text) : INetworkAction<PostChatMessageAction>
{
	public static int TokenCost { get; } = 10;

	public static PostChatMessageAction FromPayload(Array<Variant> payload) => new(payload[0].AsString());

	public Array<Variant> ToPayload() => [Text];

	private const int MaxMessagesPerWindow = 3;
	private const long RateWindowMs = 3000;
	private static readonly object ServerChatLock = new();
	private static readonly System.Collections.Generic.Dictionary<string, Queue<long>> ServerRateWindows = new(StringComparer.Ordinal);
	private static readonly HashSet<string> ServerMutedPlayers = new(StringComparer.Ordinal);

	/// <summary>Host-only server mute control. Returns false if caller is not the session host.</summary>
	public static bool SetPlayerMuted(string targetPlayerId, bool muted, bool callerIsHost)
	{
		if (!callerIsHost || string.IsNullOrEmpty(targetPlayerId)) return false;
		lock (ServerChatLock)
		{
			if (muted) ServerMutedPlayers.Add(targetPlayerId);
			else ServerMutedPlayers.Remove(targetPlayerId);
		}
		return true;
	}

	public static bool IsPlayerMuted(string playerId)
	{
		lock (ServerChatLock) return !string.IsNullOrEmpty(playerId) && ServerMutedPlayers.Contains(playerId);
	}

	/// <summary>Cleans up rate-limit and mute tracking for a disconnected player.</summary>
	public static void ClearPlayerState(string playerId)
	{
		lock (ServerChatLock)
		{
			ServerRateWindows.Remove(playerId);
			ServerMutedPlayers.Remove(playerId);
		}
	}

	public static void ResetServerChatState()
	{
		lock (ServerChatLock)
		{
			ServerRateWindows.Clear();
			ServerMutedPlayers.Clear();
		}
	}

	/// <summary>Pure deterministic server-side spam check (unit-testable without Godot nodes).</summary>
	/// <summary>
	///     Authoritative sliding-window spam check (max 3 messages per 3 seconds).
	///     Every server validation counts, including identical messages; clients never mutate server rate windows.
	/// </summary>
	public static bool CheckServerRateLimit(string playerId, long nowMs, string? text = null)
	{
		if (string.IsNullOrEmpty(playerId)) return false;
		lock (ServerChatLock)
		{
			if (!ServerRateWindows.TryGetValue(playerId, out var q))
			{
				q = new Queue<long>();
				ServerRateWindows[playerId] = q;
			}
			while (q.Count > 0 && nowMs - q.Peek() > RateWindowMs)
				q.Dequeue();
			if (q.Count >= MaxMessagesPerWindow)
				return false;
			q.Enqueue(nowMs);
			return true;
		}
	}

	public ActionValidation Validate(ActionSource source)
	{
		if (string.IsNullOrEmpty(source.PlayerId))
			return Reject("Unauthenticated sender.");
		if (GSessionManager.IsServer && IsPlayerMuted(source.PlayerId))
			return Reject("Player is muted by host.");
		if (!ChatText.IsValid(Text) || Text.Length > ChatText.MaxLength)
			return Reject("Invalid chat message.");
		if (GSessionManager.IsServer && !CheckServerRateLimit(source.PlayerId, System.Environment.TickCount64))
			return Reject("Rate limit exceeded (max 3 messages per 3 seconds).");
		return Accept;
	}

	// The host's own messages aren't filtered
	public PostChatMessageAction Rewrite(ActionSource source) =>
		source.IsHost ? this : new PostChatMessageAction(GProfanityFilterManager.Filter(Text));

	public void Apply(ActionSource source) =>
		GChatManager.Add(
			new ChatMessage
			{
				SenderId = source.PlayerId,
				SenderName = GPlayers.GetPlayer(source.PlayerId)?.Name ?? string.Empty,
				Text = Text
			});

	/// <summary>Sanitizes and posts <paramref name="text" />, unless nothing is left of it.</summary>
	/// <returns>The text posted, or null if none was.</returns>
	public static string? Post(string text)
	{
		if (ChatText.Sanitize(text) is not { Length: > 0 } sanitized)
			return null;

		new PostChatMessageAction(sanitized).Submit();
		return sanitized;
	}

	[ModuleInitializer]
	internal static void Register()
	{
		NetworkActionRegistry.Register<PostChatMessageAction>();
		ChatManager.SessionCleared += ResetServerChatState;
	}
}
