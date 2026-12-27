using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private PanelContainer? _telemetryPanel;
	private Label? _telemetryLabel;
	private double _telemetryTimer;
	private readonly HashSet<ulong> _telemetrySeenMassBuffer = [];
	private readonly List<DiagnosticPartSnapshot> _diagSnapshotBuffer = [];
	private readonly HashSet<ulong> _diagSeenAsmBuffer = [];
	private readonly System.Text.StringBuilder _telemetryBuilder = new(256);
	private string _lastTelemetryText = "";

	private void BuildTelemetryPanel(Control parent)
	{
		_telemetryPanel = new PanelContainer
		{
			Name = "TelemetryPanel",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop,
			ClipContents = true
		};
		_telemetryPanel.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.04f, 0.07f, 0.11f, 0.88f), 10));
		_telemetryPanel.AnchorLeft = 1.0f;
		_telemetryPanel.AnchorRight = 1.0f;
		_telemetryPanel.AnchorTop = 0.0f;
		_telemetryPanel.AnchorBottom = 0.0f;
		_telemetryPanel.OffsetLeft = -336;
		_telemetryPanel.OffsetRight = -16;
		_telemetryPanel.OffsetTop = 86;
		_telemetryPanel.OffsetBottom = 390;
		parent.AddChild(_telemetryPanel);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 4);
		_telemetryPanel.AddChild(vbox);

		var header = new HBoxContainer();
		var title = new Label
		{
			Text = MobileLanguage.T("Telemetry"),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			VerticalAlignment = VerticalAlignment.Center
		};
		title.SetMeta("mobile_text", "Telemetry");
		title.AddThemeFontSizeOverride("font_size", 15);
		title.AddThemeColorOverride("font_color", Colors.Aquamarine);
		header.AddChild(title);

		var closeBtn = MakeButton("×", 40, 34, ButtonBg);
		closeBtn.Pressed += () => SetTelemetryVisible(false);
		header.AddChild(closeBtn);
		vbox.AddChild(header);

		_telemetryLabel = new Label
		{
			Text = L("Simülasyon bekleniyor...", "Waiting for simulation..."),
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		_telemetryLabel.AddThemeFontSizeOverride("font_size", 13);
		_telemetryLabel.AddThemeColorOverride("font_color", new Color(0.90f, 0.94f, 0.98f));
		vbox.AddChild(_telemetryLabel);
	}

	private void SetTelemetryVisible(bool visible)
	{
		if (_telemetryPanel is null)
			return;
		_telemetryPanel.Visible = visible;
		_telemetryTimer = TelemetryFormatter.SampleIntervalSeconds;
	}

	private void ToggleTelemetry() =>
		SetTelemetryVisible(_telemetryPanel is not { Visible: true });

	private void TelemetryTick(double delta)
	{
		if (_telemetryPanel is not { Visible: true } || _telemetryLabel is null)
			return;

		_telemetryTimer += delta;
		if (_telemetryTimer < TelemetryFormatter.SampleIntervalSeconds)
			return;
		_telemetryTimer = 0;

		var snap = SampleLiveTelemetry();
		var isTurkish = MobileLanguage.IsTurkish;
		_telemetryBuilder.Clear();
		if (snap is null)
		{
			_telemetryBuilder.Append(isTurkish
				? "Aktif araç yok. Koltuğa otur veya düzenlemeyi bitirip kumandayı seç."
				: "No active vehicle. Sit in a seat or finish editing and select remote.");
			var buildDiag = SampleWorkshopDiagnostics();
			if (buildDiag.Count > 0)
			{
				_telemetryBuilder.Append(isTurkish ? "\n\nAtölye Kontrolleri:" : "\n\nWorkshop Checks:");
				var count = Math.Min(buildDiag.Count, 5);
				for (var i = 0; i < count; i++)
				{
					var d = buildDiag[i];
					_telemetryBuilder.Append("\n• ").Append(isTurkish ? d.MessageTr : d.MessageEn);
				}
			}
			if (GToolManager.Construct.LastAlignmentCheck is { IsValid: false } alignErr)
				_telemetryBuilder.Append("\n[!] ").Append(isTurkish ? alignErr.ReasonTr : alignErr.ReasonEn);
			var msg = _telemetryBuilder.ToString();
			if (_lastTelemetryText != msg)
			{
				_lastTelemetryText = msg;
				_telemetryLabel.Text = msg;
			}
			return;
		}

		_telemetryBuilder.Append(TelemetryFormatter.Format(snap, isTurkish));
		var diag = SampleLiveDiagnostics();
		if (diag.Count > 0)
		{
			_telemetryBuilder.Append(isTurkish ? "\n\nMekanik Kontroller:" : "\n\nMechanical Checks:");
			var count = Math.Min(diag.Count, 5);
			for (var i = 0; i < count; i++)
			{
				var d = diag[i];
				var prefix = d.Severity switch
				{
					DiagnosticSeverity.Error => "[!] ",
					DiagnosticSeverity.Warning => "[*] ",
					_ => "[i] "
				};
				_telemetryBuilder.Append('\n').Append(prefix).Append(isTurkish ? d.MessageTr : d.MessageEn);
			}
		}
		if (GToolManager.Construct.LastAlignmentCheck is { IsValid: false } alignWarn)
			_telemetryBuilder.Append("\n[!] ").Append(isTurkish ? alignWarn.ReasonTr : alignWarn.ReasonEn);
		var text = _telemetryBuilder.ToString();
		if (_lastTelemetryText != text)
		{
			_lastTelemetryText = text;
			_telemetryLabel.Text = text;
		}
	}

	private TelemetrySnapshot? SampleLiveTelemetry()
	{
		if (ToolCommon.LocalHandle?.Creation is not { } live || live.Assemblies.Count == 0)
			return null;

		var singleGroup = -1;
		if (live.Drives.Count == 1)
		{
			foreach (var k in live.Drives.Keys)
			{
				singleGroup = k;
				break;
			}
		}

		var group = PlayerManager.Instance?.LocalHandle?.Seat?.Handle.Assembly?.ControlGroup ??
		            (live.RemoteGroup >= 0 ? live.RemoteGroup : singleGroup);
		if (group < 0)
			return null;

		_telemetrySeenMassBuffer.Clear();
		var totalMass = 0f;
		var speedMps = 0f;

		int motorCount = 0;
		float motorTargetSum = 0f, motorMeasuredSum = 0f, maxTorqueCap = 0f, maxSlip = 0f, minTcs = 1f;
		string? surface = null;

		int servoCount = 0;
		float servoTargetDeg = 0f, servoMeasuredDeg = 0f, servoErrorDeg = 0f;
		float? servoArrival = null;

		int? gearboxGear = null;
		float? transInRpm = null, transOutRpm = null, transSecondRpm = null, transInNm = null, transOutNm = null;
		float? pistonExt = null, pistonTarget = null, suspComp = null;

		TelemetrySample sample = default;

		foreach (var asm in live.Assemblies)
		{
			if (asm.IsKilled || asm.ControlGroup != group)
				continue;

			var mass = asm.Mass;
			if (float.IsFinite(mass) && mass > 0f && _telemetrySeenMassBuffer.Add(asm.GetInstanceId()))
				totalMass += mass;
			var v = asm.LinearVelocity.Length();
			if (v > speedMps)
				speedMps = v;

			var childCount = asm.GetChildCount();
			for (var c = 0; c < childCount; c++)
			{
				var child = asm.GetChild(c);
				if (child is not AssetHandle handle || !IsInstanceValid(handle) || child is not ITelemetrySource source)
					continue;

				sample = default;
				source.ReadTelemetry(ref sample);

				switch (source.TelemetryKind)
				{
					case TelemetryPartKind.Motor:
						motorCount++;
						motorTargetSum += sample.ValueA;
						motorMeasuredSum += sample.ValueB;
						if (sample.ValueC > maxTorqueCap)
							maxTorqueCap = sample.ValueC;
						if (MathF.Abs(sample.ValueD) > MathF.Abs(maxSlip))
							maxSlip = sample.ValueD;
						if (sample.ValueE < minTcs)
							minTcs = sample.ValueE;
						surface ??= sample.Text;
						break;

					case TelemetryPartKind.Servo:
						if (servoCount == 0)
						{
							servoTargetDeg = float.RadiansToDegrees(sample.ValueA);
							servoMeasuredDeg = float.RadiansToDegrees(sample.ValueB);
							servoErrorDeg = float.RadiansToDegrees(sample.ValueC);
							servoArrival = sample.OptionalFloat;
						}
						servoCount++;
						break;

					case TelemetryPartKind.Transmission:
						if (handle.AssetId == 200 && !gearboxGear.HasValue)
							gearboxGear = sample.IntValue;
						if (!transInRpm.HasValue)
						{
							transInRpm = sample.ValueA;
							transOutRpm = sample.ValueB;
							transSecondRpm = handle.AssetId == 201 ? sample.ValueC : null;
							transInNm = sample.ValueD;
							transOutNm = sample.ValueE;
						}
						break;

					case TelemetryPartKind.Piston:
						if (!pistonExt.HasValue)
						{
							pistonExt = sample.ValueA;
							pistonTarget = sample.ValueB;
						}
						break;

					case TelemetryPartKind.Suspension:
						if (!suspComp.HasValue)
							suspComp = sample.ValueA;
						break;
				}
			}
		}

		return new TelemetrySnapshot(
			speedMps,
			totalMass,
			motorCount,
			motorCount > 0 ? motorTargetSum / motorCount : 0f,
			motorCount > 0 ? motorMeasuredSum / motorCount : 0f,
			maxTorqueCap,
			maxSlip,
			minTcs,
			surface,
			servoCount,
			servoTargetDeg,
			servoMeasuredDeg,
			servoErrorDeg,
			servoArrival,
			gearboxGear,
			transInRpm,
			transOutRpm,
			transSecondRpm,
			transInNm,
			transOutNm,
			pistonExt,
			pistonTarget,
			suspComp);
	}

	private List<MechanicalDiagnosticItem> SampleLiveDiagnostics()
	{
		if (ToolCommon.LocalHandle?.Creation is not { } live || live.Assemblies.Count == 0)
			return [];
		var singleGroup = -1;
		if (live.Drives.Count == 1)
		{
			foreach (var k in live.Drives.Keys)
			{
				singleGroup = k;
				break;
			}
		}
		var group = PlayerManager.Instance?.LocalHandle?.Seat?.Handle.Assembly?.ControlGroup ??
		            (live.RemoteGroup >= 0 ? live.RemoteGroup : singleGroup);
		if (group < 0)
			return [];

		_diagSnapshotBuffer.Clear();
		_diagSeenAsmBuffer.Clear();
		var snapshots = _diagSnapshotBuffer;
		float totalMass = 0f;
		var seenAsm = _diagSeenAsmBuffer;
		foreach (var asm in live.Assemblies)
		{
			if (asm.IsKilled || asm.ControlGroup != group) continue;
			if (seenAsm.Add(asm.GetInstanceId()))
				totalMass += asm.Mass;
			var childCount = asm.GetChildCount();
			for (var c = 0; c < childCount; c++)
			{
				var child = asm.GetChild(c);
				if (child is not AssetHandle h || !IsInstanceValid(h)) continue;
				var id = h.AssetId;
				var props = h.Instance.Properties.Source.All;
				var isMotor = MotorProfiles.IsMotorAsset(id);
				var isDrivetrain = id is 200 or 201 or 202 or 203 or 204 or 205 or 206 or 207;
				if (!isMotor && !isDrivetrain && id is not (15 or 20 or 210)) continue;
				var bus = props.ContainsKey("controlBus") ? h.Instance.Properties.GetValue("controlBus").AsInt64() : 0;
				double? torque = props.ContainsKey("torque") ? h.Instance.Properties.GetValue("torque").AsDouble() : null;
				var mounted = h.Assembly is not null;
				var hasOutput = h.Pieces.Count > 0 && h.Pieces[0].Assembly is not null && h.Pieces[0].Assembly != h.Assembly;
				var shorted = h.Pieces.Count > 0 && h.Pieces[0].Assembly is not null && h.Pieces[0].Assembly == h.Assembly;
				snapshots.Add(new DiagnosticPartSnapshot(
					h.InstanceId, id, mounted, hasOutput, shorted, false, bus != 0, torque, asm.Mass));
			}
		}
		return MechanicalDiagnostics.Analyze(snapshots, totalMass);
	}

	private List<MechanicalDiagnosticItem> SampleWorkshopDiagnostics()
	{
		if (LocalPlot is not { } plot)
			return [];
		_diagSnapshotBuffer.Clear();
		var snapshots = _diagSnapshotBuffer;
		float totalMass = 0f;
		foreach (var inst in plot.Instances.GetAll())
		{
			var id = inst.Asset.Id;
			var props = inst.Properties.Source.All;
			var isMotor = MotorProfiles.IsMotorAsset(id);
			var isDrivetrain = id is 200 or 201 or 202 or 203 or 204 or 205 or 206 or 207;
			totalMass += 50f;
			if (!isMotor && !isDrivetrain && id is not (15 or 20 or 210)) continue;
			var bus = props.ContainsKey("controlBus") ? inst.Properties.GetValue("controlBus").AsInt64() : 0;
			double? torque = props.ContainsKey("torque") ? inst.Properties.GetValue("torque").AsDouble() : null;
			snapshots.Add(new DiagnosticPartSnapshot(
				inst.Id, id, true, true, false, false, bus != 0, torque, 50f));
		}
		return MechanicalDiagnostics.Analyze(snapshots, totalMass);
	}
}
