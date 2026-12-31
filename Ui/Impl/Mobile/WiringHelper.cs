using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Semantic connection types for the Evertech-style wiring tool.</summary>
public enum WireConnectionType
{
	ThrottleReverse,
	Steering,
	Brake,
	GearShift,
	Clutch,
	DiffLock,
	HydraulicPiston,
	Auxiliary
}

/// <summary>Channel metadata for wiring seats/remote sources to controllable mechanical targets.</summary>
public sealed record WiringChannelInfo(
	int ChannelId,
	Key ForwardKey,
	Key ReverseKey,
	string LabelTr,
	string LabelEn,
	string ShortTr,
	string ShortEn,
	Color WireColor);

/// <summary>
///     Shared wiring rules and visual color/label conventions for Alpha 0.5.0 Part 2 and Alpha 0.5.2 Part 2.
///     Uses existing controlBus and key-pair bindings without creating a second input dispatcher.
/// </summary>
public static class WiringHelper
{
	public const long AutoBus = 0;
	public const long RemoteBus = -1;
	public const long DisconnectBus = -2;

	public const int ChannelThrottle = 0;
	public const int ChannelSteer = 1;
	public const int ChannelAux1 = 2;
	public const int ChannelAux2 = 3;
	public const int ChannelBrake = 4;

	public static readonly IReadOnlyList<WiringChannelInfo> Channels =
	[
		new(ChannelThrottle, Key.W, Key.S, "Gaz / Geri (W/S)", "Throttle / Rev (W/S)", "Gaz", "Throttle", Colors.Orange),
		new(ChannelSteer, Key.A, Key.D, "Direksiyon (A/D)", "Steering (A/D)", "Direksiyon", "Steer", Colors.DodgerBlue),
		new(ChannelAux1, Key.T, Key.G, "Yardımcı 1 / Vites (T/G)", "Aux 1 / Shift (T/G)", "Vites/Y1", "Shift/Aux1", Colors.LimeGreen),
		new(ChannelAux2, Key.R, Key.F, "Yardımcı 2 / Kavrama (R/F)", "Aux 2 / Clutch (R/F)", "Y2/Kavr.", "Aux2/Clutch", new Color(0.22f, 0.88f, 0.58f)),
		new(ChannelBrake, Key.Space, Key.Shift, "Fren (Space)", "Brake (Space)", "Fren", "Brake", Colors.Crimson)
	];

	public static WiringChannelInfo GetChannel(int channelId) =>
		channelId >= 0 && channelId < Channels.Count ? Channels[channelId] : Channels[0];

	public static int FindChannelByForwardKey(Key key)
	{
		for (var i = 0; i < Channels.Count; i++)
			if (Channels[i].ForwardKey == key)
				return Channels[i].ChannelId;
		return -1;
	}

	public static (Key Forward, Key Reverse) GetKeys(int channelId)
	{
		var info = GetChannel(channelId);
		return (info.ForwardKey, info.ReverseKey);
	}

	public static Color GetWireColor(int channelId) => GetChannel(channelId).WireColor;

	public static string GetChannelLabel(int channelId, bool turkish)
	{
		var info = GetChannel(channelId);
		return turkish ? info.LabelTr : info.LabelEn;
	}

	public static string GetChannelShortLabel(int channelId, bool turkish)
	{
		var info = GetChannel(channelId);
		return turkish ? info.ShortTr : info.ShortEn;
	}

	/// <summary>Automatically suggests the best semantic connection type for a target part.</summary>
	public static WireConnectionType SuggestConnectionType(int assetId, IReadOnlyCollection<string> propertyKeys) =>
		assetId switch
		{
			13 or >= 220 and <= 225 or >= 230 and <= 235 or >= 240 and <= 242 => WireConnectionType.ThrottleReverse,
			15 or 210 => WireConnectionType.Steering,
			206 => WireConnectionType.Brake,
			200 => WireConnectionType.GearShift,
			205 => WireConnectionType.Clutch,
			201 => WireConnectionType.DiffLock,
			20 => WireConnectionType.HydraulicPiston,
			_ when propertyKeys.Contains("maxAngle") => WireConnectionType.Steering,
			_ when propertyKeys.Contains("extendKey") => WireConnectionType.HydraulicPiston,
			_ when propertyKeys.Contains("torque") => WireConnectionType.ThrottleReverse,
			_ => WireConnectionType.Auxiliary
		};

	public static int ChannelForConnectionType(WireConnectionType type) => type switch
	{
		WireConnectionType.ThrottleReverse => ChannelThrottle,
		WireConnectionType.Steering => ChannelSteer,
		WireConnectionType.Brake => ChannelBrake,
		WireConnectionType.GearShift => ChannelAux1,
		WireConnectionType.HydraulicPiston => ChannelAux1,
		WireConnectionType.Clutch => ChannelAux2,
		WireConnectionType.DiffLock => ChannelAux2,
		WireConnectionType.Auxiliary => ChannelAux2,
		_ => ChannelThrottle
	};

	public static Color GetConnectionColor(WireConnectionType type) => type switch
	{
		WireConnectionType.ThrottleReverse => Colors.Orange,
		WireConnectionType.Steering => Colors.DodgerBlue,
		WireConnectionType.Brake => Colors.Crimson,
		WireConnectionType.GearShift => Colors.LimeGreen,
		WireConnectionType.Clutch => new Color(0.22f, 0.88f, 0.58f),
		WireConnectionType.DiffLock => Colors.Cyan,
		WireConnectionType.HydraulicPiston => Colors.Gold,
		WireConnectionType.Auxiliary => Colors.Orchid,
		_ => Colors.White
	};

	public static string GetConnectionLabel(WireConnectionType type, bool turkish) => type switch
	{
		WireConnectionType.ThrottleReverse => turkish ? "Gaz / Geri" : "Throttle / Reverse",
		WireConnectionType.Steering => turkish ? "Direksiyon" : "Steering",
		WireConnectionType.Brake => turkish ? "Fren" : "Brake",
		WireConnectionType.GearShift => turkish ? "Vites" : "Gear Shift",
		WireConnectionType.Clutch => turkish ? "Debriyaj" : "Clutch",
		WireConnectionType.DiffLock => turkish ? "Dif. Kilidi" : "Diff Lock",
		WireConnectionType.HydraulicPiston => turkish ? "Hidrolik Piston" : "Hydraulic Piston",
		WireConnectionType.Auxiliary => turkish ? "Yardımcı" : "Auxiliary",
		_ => turkish ? "Bağlantı" : "Connection"
	};

	public static bool IsControlSource(IReadOnlyCollection<string> propertyKeys) =>
		propertyKeys.Contains("hasControls");

	public static (string ForwardKeyName, string ReverseKeyName)? ResolveBindingPair(IReadOnlyCollection<string> propertyKeys)
	{
		if (propertyKeys.Contains("forwardKey") && propertyKeys.Contains("reverseKey"))
			return ("forwardKey", "reverseKey");
		if (propertyKeys.Contains("extendKey") && propertyKeys.Contains("retractKey"))
			return ("extendKey", "retractKey");
		if (propertyKeys.Contains("powerUpKey") && propertyKeys.Contains("powerDownKey"))
			return ("powerUpKey", "powerDownKey");
		return null;
	}

	public static string GetRecommendedHint(int assetId, bool turkish) => assetId switch
	{
		200 => turkish ? "Öneri: Vites kontrolü" : "Tip: Gear shift control",
		205 => turkish ? "Öneri: Debriyaj kontrolü" : "Tip: Clutch control",
		201 => turkish ? "Öneri: Diferansiyel kilidi" : "Tip: Diff lock control",
		206 => turkish ? "Öneri: Fren kontrolü" : "Tip: Brake control",
		20 => turkish ? "Öneri: Hidrolik piston kontrolü" : "Tip: Hydraulic piston control",
		13 or >= 220 and <= 225 or >= 230 and <= 235 => turkish ? "Öneri: Gaz ve geri sürüş" : "Tip: Throttle & reverse",
		15 or 210 => turkish ? "Öneri: Direksiyon kontrolü" : "Tip: Steering control",
		_ => turkish ? "Kaynak seç → hedef parçaya dokun" : "Pick source → tap target part"
	};

	/// <summary>Checks whether two controlBus IDs belong to the same isolated vehicle.</summary>
	public static bool AreBusesIsolated(long busA, long busB) =>
		busA > 0 && busB > 0 && busA != busB;

	/// <summary>Maps a target part directly to its semantic per-vehicle ControlGroupKind.</summary>
	public static ControlGroupKind SuggestGroupKind(int assetId, IReadOnlyCollection<string> propertyKeys) =>
		SuggestConnectionType(assetId, propertyKeys) switch
		{
			WireConnectionType.ThrottleReverse => ControlGroupKind.Throttle,
			WireConnectionType.Steering => ControlGroupKind.Steering,
			WireConnectionType.Brake => ControlGroupKind.Brake,
			WireConnectionType.GearShift => ControlGroupKind.GearShift,
			WireConnectionType.Clutch => ControlGroupKind.Clutch,
			WireConnectionType.DiffLock => ControlGroupKind.DiffLock,
			WireConnectionType.HydraulicPiston => ControlGroupKind.Hydraulic,
			_ => ControlGroupKind.Auxiliary
		};
}
