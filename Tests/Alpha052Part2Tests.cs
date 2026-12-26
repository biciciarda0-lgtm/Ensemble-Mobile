using EnsembleRoot.Common.Input;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Ui.Mobile;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

/// <summary>
///     Alpha 0.5.2 Part 2 REV6 unit & contract tests (async placement IDs, server-side chat spam/mute,
///     control group integrity, capacity, and mobile chat lifecycle).
///     Pure C# tests run with `dotnet test`.
///     Godot scene-loading & physical clearance tests run with `godot --headless --script res://Tests/godot_rev3_verify.gd`.
/// </summary>
public class Alpha052Part2Tests
{
	[Fact]
	public void ServerChat_RateLimiter_Blocks4thMessageInside3Seconds()
	{
		PostChatMessageAction.ResetServerChatState();
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerA", 1_000));
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerA", 1_500));
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerA", 2_000));
		Assert.False(PostChatMessageAction.CheckServerRateLimit("playerA", 2_200));
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerB", 2_200));
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerA", 4_200));
		PostChatMessageAction.ClearPlayerState("playerA");
		Assert.True(PostChatMessageAction.CheckServerRateLimit("playerA", 4_250));
	}

	[Fact]
	public void ServerChat_IdenticalMessagesCannotBypassRateLimit()
	{
		PostChatMessageAction.ResetServerChatState();
		for (var i = 0; i < 3; i++) Assert.True(PostChatMessageAction.CheckServerRateLimit("repeat", 1000 + i, "same"));
		Assert.False(PostChatMessageAction.CheckServerRateLimit("repeat", 1003, "same"));
	}

	[Fact]
	public void ServerChat_HostOnlyMute_BlocksNonHostAndAppliesGlobally()
	{
		PostChatMessageAction.ResetServerChatState();
		// Non-host cannot mute or unmute
		Assert.False(PostChatMessageAction.SetPlayerMuted("griefer", true, callerIsHost: false));
		Assert.False(PostChatMessageAction.IsPlayerMuted("griefer"));

		// Host mutes globally
		Assert.True(PostChatMessageAction.SetPlayerMuted("griefer", true, callerIsHost: true));
		Assert.True(PostChatMessageAction.IsPlayerMuted("griefer"));

		// Non-host cannot unmute
		Assert.False(PostChatMessageAction.SetPlayerMuted("griefer", false, callerIsHost: false));
		Assert.True(PostChatMessageAction.IsPlayerMuted("griefer"));

		// Session reset clears mute state
		PostChatMessageAction.ResetServerChatState();
		Assert.False(PostChatMessageAction.IsPlayerMuted("griefer"));
	}

	[Fact]
	public void ControlGroups_CloneProfile_UsesExactOldToNewInstanceIdMapping()
	{
		var store = new VehicleControlGroupStore();
		var boom = store.CreateGroup(10, "Ana kol", ControlGroupKind.Hydraulic);
		var bucket = store.CreateGroup(10, "Kova", ControlGroupKind.Hydraulic);
		store.AssignTarget(10, boom.GroupId, 501);
		store.AssignTarget(10, bucket.GroupId, 502);

		// Simulated server-assigned IDs (different from source IDs)
		var exactServerMap = new Dictionary<int, int> { [501] = 9001, [502] = 9002 };
		var clone = store.CloneProfile(10, 20, exactServerMap);

		Assert.Equal([9001], clone.FindGroup(boom.GroupId)!.TargetInstanceIds);
		Assert.Equal([9002], clone.FindGroup(bucket.GroupId)!.TargetInstanceIds);
		Assert.DoesNotContain(501, clone.FindGroup(boom.GroupId)!.TargetInstanceIds);
	}

	[Fact]
	public void ControlGroups_24GroupsWithTargets_SerializeSafelyUnder8192WithoutThrowing()
	{
		var store = new VehicleControlGroupStore();
		const long bus = 9001;
		store.CreateGroup(bus, "Gaz", ControlGroupKind.Throttle);
		store.CreateGroup(bus, "Direksiyon", ControlGroupKind.Steering);
		store.CreateGroup(bus, "Fren", ControlGroupKind.Brake);
		store.CreateGroup(bus, "Vites", ControlGroupKind.GearShift);
		store.CreateGroup(bus, "Debriyaj", ControlGroupKind.Clutch);
		store.CreateGroup(bus, "Dif. Kilidi", ControlGroupKind.DiffLock);
		for (var i = 0; i < VehicleControlGroupStore.AuxiliaryPoolCount; i++)
		{
			var g = store.CreateGroup(bus, $"Hidrolik {i + 1}", ControlGroupKind.Hydraulic);
			for (var t = 0; t < 3; t++)
				store.AssignTarget(bus, g.GroupId, 1000 + i * 10 + t);
		}

		Assert.Equal(VehicleControlGroupStore.MaxGroupsPerVehicle, store.GetOrCreateProfile(bus).Groups.Count);
		Assert.True(store.TrySerializeProfile(bus, out var json, out var err), err);
		Assert.InRange(json.Length, 1, VehicleControlGroupStore.MaxSerializedLength);
		Assert.True(VehicleControlGroupStore.TryDeserializeProfile(json, out var restored, out var deErr), deErr);
		Assert.Equal(VehicleControlGroupStore.MaxGroupsPerVehicle, restored!.Groups.Count);
	}

	[Fact]
	public void ControlGroups_ExhaustingPool_AndInvalidProfiles_AreSafelyRejected()
	{
		var store = new VehicleControlGroupStore();
		const long bus = 777;
		var created = 0;
		for (var i = 0; i < VehicleControlGroupStore.MaxGroupsPerVehicle + 5; i++)
			if (store.TryCreateGroup(bus, $"G{i}", ControlGroupKind.Hydraulic, out var g, out _))
			{
				created++;
				Assert.NotEqual(Key.Pageup, g!.ForwardKey);
				Assert.NotEqual(Key.Pagedown, g.ReverseKey);
			}
		Assert.Equal(VehicleControlGroupStore.AuxiliaryPoolCount, created);

		Assert.False(VehicleControlGroupStore.TryDeserializeProfile("{bad-json", out _, out _));
		var badKind = new VehicleControlProfile
		{
			ControlBus = 1,
			Groups = [new ControlGroupDefinition { GroupId = "g1", Name = "A", Kind = (ControlGroupKind)999, ForwardKey = Key.U, ReverseKey = Key.J }]
		};
		Assert.False(VehicleControlGroupStore.ValidateProfile(badKind, out _));
	}

	[Fact(Skip = "Godot native Variant/Dictionary requires an initialized engine; run in Godot integration tests")]
	public void SevenPresetTemplates_EmbedValidControlGroupsOnSeat()
	{
		Assert.Equal(7, VehicleTemplateLibrary.All.Count);
		foreach (var tpl in VehicleTemplateLibrary.All)
		{
			var parts = tpl.Build(Vector3.Zero);
			Assert.DoesNotContain(parts, p => p.AssetId == 13);
			var seat = Assert.Single(parts, p => p.AssetId == 14);
			var json = seat.Properties[VehicleControlGroupStore.SeatPropertyName].AsString();
			Assert.True(VehicleControlGroupStore.TryDeserializeProfile(json, out var profile, out var err), err);
			Assert.NotEmpty(profile!.Groups);
		}
	}

	[Fact]
	public void MobileChat_Sanitizer_HistoryClear_AndSystemMessages_WorkCleanly()
	{
		var cleaned = MobileChatSanitizer.SanitizeMessage("[url=http://evil][b]Selam[/b][/url] çğıöşü ÇĞİÖŞÜ\r\n");
		Assert.Equal("Selam çğıöşü ÇĞİÖŞÜ", cleaned);
		Assert.Equal(256, MobileChatSanitizer.SanitizeMessage(new string('ş', 300)).Length);

		var history = new MobileChatHistory(100);
		history.Add(new MobileChatEntry("p1", "", "Ali sunucuya katıldı.", DateTime.Now, true), panelOpen: false);
		Assert.Equal(0, history.UnreadCount); // System messages do not inflate unread badge
		history.Add(new MobileChatEntry("p1", "Ali", "Merhaba", DateTime.Now, false), panelOpen: false);
		Assert.Equal(1, history.UnreadCount);
		history.Clear();
		Assert.Empty(history.Entries);
		Assert.Equal(0, history.UnreadCount);
	}
}
