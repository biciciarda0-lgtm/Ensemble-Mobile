using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Text;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Chat;
using EnsembleRoot.Sessions;
using EnsembleRoot.Sessions.Api;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _chatToggleBtn;
	private PanelContainer? _chatPanel;
	private VBoxContainer? _chatList;
	private ScrollContainer? _chatScroll;
	private LineEdit? _chatInput;
	private Label? _chatToast;
	private double _chatToastTimer;
	private bool _chatOpen;
	private bool _chatHooked;
	private bool _chatTypingSinkActive;
	private readonly MobileChatHistory _chatHistory = new(100);
	private readonly ChatRateLimiter _chatRateLimiter = new(3, 3.0);
	private readonly ChatMuteList _chatMuteList = new();
	private readonly Dictionary<string, string> _knownPlayers = new(StringComparer.Ordinal);
	private readonly HashSet<string> _chatCurrentIdsBuffer = new(StringComparer.Ordinal);
	private readonly List<string> _chatRemovedIdsBuffer = [];
	private double _chatClock;
	private double _playerPollTimer;
	private SessionMode _lastChatSessionMode = SessionMode.SinglePlayer;

	private static bool IsMultiplayerSession =>
		GSessionManager.IsActive && GSessionManager.Mode != SessionMode.SinglePlayer;

	private void BuildChat(Control parent)
	{
		_chatToggleBtn = MakeButton(L("Sohbet", "Chat"), 102, 50, ButtonBg);
		_chatToggleBtn.Name = "MobileChatToggle";
		_chatToggleBtn.Visible = false;
		_chatToggleBtn.Pressed += ToggleChatPanel;
		Pin(parent, _chatToggleBtn, 16, 204);

		_chatToast = new Label
		{
			Name = "MobileChatToast",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(280, 0)
		};
		_chatToast.AddThemeFontSizeOverride("font_size", 15);
		_chatToast.AddThemeColorOverride("font_color", Colors.White);
		_chatToast.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.85f));
		Pin(parent, _chatToast, 128, 208);

		_chatPanel = new PanelContainer
		{
			Name = "MobileChatPanel",
			Visible = false,
			CustomMinimumSize = new Vector2(360, 250)
		};
		_chatPanel.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.05f, 0.08f, 0.13f, 0.94f), 12));
		Pin(parent, _chatPanel, 16, 260);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 6);
		_chatPanel.AddChild(vbox);

		var header = new HBoxContainer();
		vbox.AddChild(header);
		var title = new Label
		{
			Text = L("Çok Oyunculu Sohbet", "Multiplayer Chat"),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		title.AddThemeFontSizeOverride("font_size", 15);
		title.AddThemeColorOverride("font_color", Colors.SkyBlue);
		header.AddChild(title);
		var closeBtn = MakeButton("×", 40, 34, DangerBg);
		closeBtn.Pressed += ToggleChatPanel;
		header.AddChild(closeBtn);

		_chatScroll = new ScrollContainer
		{
			CustomMinimumSize = new Vector2(340, 152),
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		vbox.AddChild(_chatScroll);
		_chatList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_chatList.AddThemeConstantOverride("separation", 3);
		_chatScroll.AddChild(_chatList);

		var inputRow = new HBoxContainer();
		vbox.AddChild(inputRow);
		_chatInput = new LineEdit
		{
			PlaceholderText = L("Mesaj yaz...", "Type a message..."),
			MaxLength = ChatText.MaxLength,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(220, 44)
		};
		_chatInput.FocusEntered += OnChatInputFocusEntered;
		_chatInput.FocusExited += OnChatInputFocusExited;
		_chatInput.TextSubmitted += _ => SendChatFromUi();
		inputRow.AddChild(_chatInput);

		var sendBtn = MakeButton(L("Gönder", "Send"), 84, 44, AccentBg);
		sendBtn.Pressed += SendChatFromUi;
		inputRow.AddChild(sendBtn);

		TryHookChatManager();
	}

	private void TryHookChatManager()
	{
		if (_chatHooked || ChatManager.Instance is not { } mgr) return;
		_chatHooked = true;
		mgr.MessageAdded += OnNetworkChatMessage;
	}

	private void ToggleChatPanel()
	{
		_chatOpen = !_chatOpen;
		if (_chatPanel is not null) _chatPanel.Visible = _chatOpen && IsMultiplayerSession;
		if (_chatOpen)
		{
			_chatHistory.MarkAllRead();
			if (_chatToast is not null) _chatToast.Visible = false;
			RefreshChatBadge();
			_chatInput?.GrabFocus();
		}
		else
		{
			ReleaseChatFocus();
		}
	}

	private void OnChatInputFocusEntered()
	{
		ClearPedals();
		TouchInput.HeldKeys.Clear();
		if (!_chatTypingSinkActive)
		{
			_chatTypingSinkActive = true;
			InputSink.Sink.Acquire(this);
		}
		if (OS.HasFeature("android"))
			DisplayServer.VirtualKeyboardShow(_chatInput?.Text ?? string.Empty);
	}

	private void CleanupChat()
	{
		if (_chatHooked && ChatManager.Instance is { } mgr)
			mgr.MessageAdded -= OnNetworkChatMessage;
		_chatHooked = false;
		ReleaseChatFocus();
		_chatHistory.Clear();
		_chatRateLimiter.Clear();
		_chatMuteList.Clear();
		_knownPlayers.Clear();
		if (_chatList is not null)
		{
			foreach (var child in _chatList.GetChildren())
			{
				_chatList.RemoveChild(child);
				child.QueueFree();
			}
		}
		RefreshChatBadge();
	}

	private void OnChatInputFocusExited()
	{
		if (_chatTypingSinkActive)
		{
			_chatTypingSinkActive = false;
			InputSink.Sink.Release(this);
		}
		if (OS.HasFeature("android"))
			DisplayServer.VirtualKeyboardHide();
	}

	private void ReleaseChatFocus()
	{
		if (GodotObject.IsInstanceValid(_chatInput) && _chatInput!.IsInsideTree() && _chatInput.HasFocus())
			_chatInput.ReleaseFocus();
		OnChatInputFocusExited();
	}

	private void SendChatFromUi()
	{
		if (_chatInput is null || !IsMultiplayerSession) return;
		var sanitized = MobileChatSanitizer.SanitizeMessage(_chatInput.Text);
		_chatInput.Text = string.Empty;
		if (sanitized.Length == 0) return;
		var localId = GPlayers.Local?.Id ?? "local";
		if (!_chatRateLimiter.Allow(localId, _chatClock))
		{
			ShowChatToast(L("Çok hızlı mesaj gönderiyorsun.", "Sending messages too fast."));
			return;
		}
		PostChatMessageAction.Post(sanitized);
	}

	private void OnNetworkChatMessage(ChatMessage msg)
	{
		if (_chatMuteList.IsMuted(msg.SenderId)) return;
		var clean = MobileChatSanitizer.SanitizeMessage(msg.Text);
		if (clean.Length == 0) return;
		var senderName = string.IsNullOrWhiteSpace(msg.SenderName) ? L("Oyuncu", "Player") : ChatText.ShortenName(msg.SenderName);
		var entry = new MobileChatEntry(msg.SenderId, senderName, clean, DateTime.Now, false);
		_chatHistory.Add(entry, _chatOpen);
		AppendChatEntryUi(entry);
		if (!_chatOpen) ShowChatToast($"{entry.FormatTime()} {entry.SenderName}: {entry.Text}");
		RefreshChatBadge();
	}

	private void ShowChatToast(string text)
	{
		if (_chatToast is null || !IsMultiplayerSession) return;
		_chatToast.Text = text;
		_chatToast.Visible = true;
		_chatToastTimer = 4.5;
	}

	private void RefreshChatBadge()
	{
		if (_chatToggleBtn is null) return;
		var unread = _chatHistory.UnreadCount;
		_chatToggleBtn.Text = unread > 0 ? $"{L("Sohbet", "Chat")} ({unread})" : L("Sohbet", "Chat");
	}

	private void AppendChatEntryUi(MobileChatEntry entry)
	{
		if (_chatList is null) return;
		while (_chatList.GetChildCount() >= _chatHistory.Capacity)
		{
			var oldest = _chatList.GetChild(0);
			_chatList.RemoveChild(oldest);
			oldest.QueueFree();
		}
		var row = new HBoxContainer();
		var lbl = new Label
		{
			Text = entry.IsSystem
				? $"[{entry.FormatTime()}] {entry.Text}"
				: $"[{entry.FormatTime()}] {entry.SenderName}: {entry.Text}",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		lbl.AddThemeFontSizeOverride("font_size", 14);
		lbl.AddThemeColorOverride("font_color", entry.IsSystem ? Colors.Gold : Colors.White);
		row.AddChild(lbl);

		var isHost = GSessionManager.IsServer;
		if (isHost && !entry.IsSystem && !string.Equals(entry.SenderId, GPlayers.Local?.Id, StringComparison.Ordinal))
		{
			var muteId = entry.SenderId;
			var muteBtn = MakeButton(_chatMuteList.IsMuted(muteId) ? L("Aç", "Unm") : L("Sustur", "Mute"), 58, 28, DangerBg);
			muteBtn.Pressed += () =>
			{
				var nextMuted = !PostChatMessageAction.IsPlayerMuted(muteId);
				if (PostChatMessageAction.SetPlayerMuted(muteId, nextMuted, GSessionManager.IsServer))
				{
					if (nextMuted) _chatMuteList.Mute(muteId); else _chatMuteList.Unmute(muteId);
					muteBtn.Text = nextMuted ? L("Aç", "Unm") : L("Sustur", "Mute");
				}
			};
			row.AddChild(muteBtn);
		}
		_chatList.AddChild(row);
		if (_chatScroll is not null) _chatScroll.ScrollVertical = int.MaxValue;
	}

	private void ChatTick(double delta)
	{
		_chatClock += delta;
		TryHookChatManager();
		var mp = IsMultiplayerSession;
		if (_chatToggleBtn is not null) _chatToggleBtn.Visible = mp && !_hudEditorActive;
		if (_lastChatSessionMode != GSessionManager.Mode)
		{
			_lastChatSessionMode = GSessionManager.Mode;
			if (!mp)
			{
				CleanupChat();
				PostChatMessageAction.ResetServerChatState();
				TryHookChatManager();
			}
		}
		if (!mp)
		{
			if (_chatOpen) ToggleChatPanel();
			if (_chatToast is not null) _chatToast.Visible = false;
			return;
		}
		if (_chatToastTimer > 0)
		{
			_chatToastTimer -= delta;
			if (_chatToastTimer <= 0 && _chatToast is not null)
				_chatToast.Visible = false;
		}
		// Poll player join / leave at 0.5 s cadence (zero per-frame HashSet allocation).
		_playerPollTimer += delta;
		if (_playerPollTimer < 0.5) return;
		_playerPollTimer = 0;
		if (GPlayers.GetAll() is { } players)
		{
			_chatCurrentIdsBuffer.Clear();
			foreach (var pl in players)
			{
				_chatCurrentIdsBuffer.Add(pl.Id);
				if (!_knownPlayers.ContainsKey(pl.Id))
				{
					var cleanName = ChatText.ShortenName(pl.Name);
					_knownPlayers[pl.Id] = cleanName;
					if (_knownPlayers.Count > 1)
					{
						var msg = MobileChatHistory.FormatJoinMessage(cleanName, MobileLanguage.IsTurkish);
						var sys = new MobileChatEntry(pl.Id, "", msg, DateTime.Now, true);
						_chatHistory.Add(sys, _chatOpen);
						AppendChatEntryUi(sys);
					}
				}
			}
			_chatRemovedIdsBuffer.Clear();
			foreach (var id in _knownPlayers.Keys)
				if (!_chatCurrentIdsBuffer.Contains(id))
					_chatRemovedIdsBuffer.Add(id);
			for (var i = 0; i < _chatRemovedIdsBuffer.Count; i++)
			{
				var oldId = _chatRemovedIdsBuffer[i];
				var oldName = _knownPlayers[oldId];
				_knownPlayers.Remove(oldId);
				_chatRateLimiter.Remove(oldId);
				PostChatMessageAction.ClearPlayerState(oldId);
				var msg = MobileChatHistory.FormatLeaveMessage(oldName, MobileLanguage.IsTurkish);
				var sys = new MobileChatEntry(oldId, "", msg, DateTime.Now, true);
				_chatHistory.Add(sys, _chatOpen);
				AppendChatEntryUi(sys);
			}
		}
	}
}
