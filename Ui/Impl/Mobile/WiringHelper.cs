using Godot;

namespace EnsembleRoot.Ui.Mobile;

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
///     Shared wiring rules and visual color/label conventions for Alpha 0.5.0 Part 2.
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
		200 => turkish ? "Öneri: Vites için T/G (Yardımcı 1)" : "Tip: Use T/G (Aux 1) for shifting",
		205 => turkish ? "Öneri: Kavrama için R/F (Yardımcı 2) veya T/G" : "Tip: Use R/F (Aux 2) or T/G for clutch",
		206 => turkish ? "Öneri: Fren için Space (Fren kanalı)" : "Tip: Use Space (Brake channel) for disc brake",
		20 => turkish ? "Öneri: Piston için T/G veya R/F" : "Tip: Use T/G or R/F for piston ram",
		13 => turkish ? "Öneri: Tekerlek motoru için W/S (Gaz)" : "Tip: Use W/S (Throttle) for wheel motor",
		15 or 210 => turkish ? "Öneri: Direksiyon için A/D" : "Tip: Use A/D (Steering) for steering",
		_ => turkish ? "Kaynak seç → hedef parçaya dokun" : "Pick source → tap target part"
	};

	/// <summary>Checks whether two controlBus IDs belong to the same isolated vehicle.</summary>
	public static bool AreBusesIsolated(long busA, long busB) =>
		busA > 0 && busB > 0 && busA != busB;
}
