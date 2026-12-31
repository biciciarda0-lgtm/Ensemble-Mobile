using Godot;

namespace EnsembleRoot.Scripts.Assets.Wheels;

/// <summary>
///     Builds and caches low-poly, mobile-friendly 3D procedural meshes and shared materials
///     for every wheel archetype in <see cref="WheelCatalog" />.
///     Each wheel is separated into a tire carcass mesh (rubber + 3D tread lugs) and a rim mesh
///     (recessed dish, spokes, beadlock bolts, hub cap, and optional brake disc) so draw calls
///     and memory stay low while Paintable keeps the metallic rim untouched.
/// </summary>
public static class WheelMeshFactory
{
	private sealed record CachedWheelMeshes(ArrayMesh TireMesh, ArrayMesh RimMesh);

	private static readonly Dictionary<WheelArchetype, CachedWheelMeshes> Cache = [];

	private static StandardMaterial3D? _rubberMaterial;
	private static StandardMaterial3D? _alloyRimMaterial;
	private static StandardMaterial3D? _darkSteelMaterial;
	private static StandardMaterial3D? _tractorRimMaterial;
	private static StandardMaterial3D? _kartRimMaterial;

	public static (ArrayMesh TireMesh, ArrayMesh RimMesh) GetOrCreateMeshes(WheelArchetype archetype)
	{
		if (Cache.TryGetValue(archetype, out var cached))
			return (cached.TireMesh, cached.RimMesh);

		var spec = WheelCatalog.GetByArchetype(archetype);
		var tireMesh = BuildTireMesh(spec);
		var rimMesh = BuildRimMesh(spec);

		cached = new CachedWheelMeshes(tireMesh, rimMesh);
		Cache[archetype] = cached;
		return (tireMesh, rimMesh);
	}

	public static StandardMaterial3D GetTireMaterial()
	{
		if (_rubberMaterial is not null && GodotObject.IsInstanceValid(_rubberMaterial))
			return _rubberMaterial;

		var tex = Main.IsHeadlessServer ? null : GD.Load<Texture2D>("res://assets/dev65/rubber.jpg");
		_rubberMaterial = new StandardMaterial3D
		{
			DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Burley,
			SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
			AlbedoColor = new Color(0.24f, 0.24f, 0.26f),
			AlbedoTexture = tex,
			Roughness = 0.9f,
			NormalEnabled = true,
			NormalScale = .38f,
			NormalTexture = Main.IsHeadlessServer ? null : GD.Load<Texture2D>("res://assets/dev65/rubber_NormalGL.jpg"),
			RoughnessTexture = Main.IsHeadlessServer ? null : GD.Load<Texture2D>("res://assets/dev65/rubber_Roughness.jpg"),
			Metallic = 0.04f,
			Uv1Triplanar = true,
			Uv1Scale = new Vector3(2.0f, 2.0f, 2.0f)
		};
		return _rubberMaterial;
	}

	public static StandardMaterial3D GetRimMaterial(WheelArchetype archetype)
	{
		var metalTex = GD.Load<Texture2D>("res://assets/dev64/alloy.png");

		return archetype switch
		{
			WheelArchetype.Tractor => _tractorRimMaterial is not null && GodotObject.IsInstanceValid(_tractorRimMaterial)
				? _tractorRimMaterial
				: _tractorRimMaterial = MakeMetalMat(new Color(0.86f, 0.72f, 0.16f), 0.35f, 0.42f, metalTex),

			WheelArchetype.OffRoad or WheelArchetype.MonsterTruck or WheelArchetype.DualTire =>
				_darkSteelMaterial is not null && GodotObject.IsInstanceValid(_darkSteelMaterial)
					? _darkSteelMaterial
					: _darkSteelMaterial = MakeMetalMat(new Color(0.32f, 0.36f, 0.42f), 0.68f, 0.38f, metalTex),

			WheelArchetype.Kart => _kartRimMaterial is not null && GodotObject.IsInstanceValid(_kartRimMaterial)
				? _kartRimMaterial
				: _kartRimMaterial = MakeMetalMat(new Color(0.84f, 0.87f, 0.92f), 0.78f, 0.26f, metalTex),

			_ => _alloyRimMaterial is not null && GodotObject.IsInstanceValid(_alloyRimMaterial)
				? _alloyRimMaterial
				: _alloyRimMaterial = MakeMetalMat(new Color(0.76f, 0.80f, 0.86f), 0.82f, 0.28f, metalTex)
		};
	}

	private static StandardMaterial3D MakeMetalMat(Color albedo, float metallic, float roughness, Texture2D? tex) =>
		new()
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
			AlbedoColor = albedo,
			AlbedoTexture = tex,
			Metallic = metallic,
			Roughness = roughness,
			Uv1Triplanar = true,
			Uv1Scale = new Vector3(1.5f, 1.5f, 1.5f)
		};

	private static ArrayMesh BuildTireMesh(WheelSpec spec)
	{
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);

		if (spec.Archetype is WheelArchetype.DualTire)
		{
			var gap = spec.Width * spec.DualGapRatio;
			var singleWidth = (spec.Width - gap) * 0.5f;
			var offset = (singleWidth + gap) * 0.5f;
			AppendSingleTireCarcass(st, spec, -offset, singleWidth);
			AppendSingleTireCarcass(st, spec, +offset, singleWidth);
			AppendTreadLugs(st, spec, -offset, singleWidth);
			AppendTreadLugs(st, spec, +offset, singleWidth);
		}
		else
		{
			AppendSingleTireCarcass(st, spec, 0f, spec.Width);
			AppendTreadLugs(st, spec, 0f, spec.Width);
		}

		st.GenerateNormals();
		st.Index();
		var mesh = st.Commit();
		if (mesh.GetSurfaceCount() > 0)
			mesh.SurfaceSetMaterial(0, GetTireMaterial());
		return mesh;
	}

	/// <summary>
	///     Revolves a contoured tire cross-section around the local Y axis.
	///     Gives every wheel real rounded sidewalls, shoulders, and inner rim bead lip.
	/// </summary>
	private static void AppendSingleTireCarcass(SurfaceTool st, WheelSpec spec, float yCenter, float width)
	{
		var outerR = MathF.Max(0.05f, spec.Radius - spec.LugHeight);
		var innerR = outerR * spec.RimRadiusRatio;
		var halfW = width * 0.5f;
		var bulge = spec.SidewallBulge * outerR * 2.0f;
		var shoulderR = outerR - MathF.Min(outerR - innerR, outerR * 0.10f);
		var midR = (innerR + shoulderR) * 0.52f;
		var lipW = halfW * 0.86f;
		var crownW = halfW * 0.78f;

		// Closed cross-section profile (r, y) ordered around the tire ring
		ReadOnlySpan<(float R, float Y)> profile =
		[
			(innerR, yCenter - lipW),
			(midR, yCenter - halfW - bulge * 0.45f),
			(shoulderR, yCenter - halfW),
			(outerR, yCenter - crownW),
			(outerR, yCenter + crownW),
			(shoulderR, yCenter + halfW),
			(midR, yCenter + halfW + bulge * 0.45f),
			(innerR, yCenter + lipW),
			(innerR, yCenter - lipW)
		];

		var segs = spec.RadialSegments;
		for (var i = 0; i < segs; i++)
		{
			var a0 = MathF.Tau * i / segs;
			var a1 = MathF.Tau * (i + 1) / segs;
			var c0 = MathF.Cos(a0);
			var s0 = MathF.Sin(a0);
			var c1 = MathF.Cos(a1);
			var s1 = MathF.Sin(a1);
			var u0 = (float)i / segs;
			var u1 = (float)(i + 1) / segs;

			for (var p = 0; p < profile.Length - 1; p++)
			{
				var (r0, y0) = profile[p];
				var (r1, y1) = profile[p + 1];
				var v0 = (float)p / (profile.Length - 1);
				var v1 = (float)(p + 1) / (profile.Length - 1);

				var p00 = new Vector3(c0 * r0, y0, s0 * r0);
				var p10 = new Vector3(c1 * r0, y0, s1 * r0);
				var p11 = new Vector3(c1 * r1, y1, s1 * r1);
				var p01 = new Vector3(c0 * r1, y1, s0 * r1);

				AddQuad(st, p00, p10, p11, p01,
					new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
			}
		}
	}

	private static void AppendTreadLugs(SurfaceTool st, WheelSpec spec, float yCenter, float width)
	{
		var baseR = MathF.Max(0.05f, spec.Radius - spec.LugHeight);
		var lugH = spec.LugHeight;
		var halfW = width * 0.5f;
		var count = spec.LugCount;
		var stepAngle = MathF.Tau / count;
		var lugArc = stepAngle * spec.LugWidthRatio;

		for (var i = 0; i < count; i++)
		{
			var angle = i * stepAngle;
			switch (spec.TreadStyle)
			{
				case WheelTreadStyle.TractorChevron:
				{
					// Distinct V-chevron lugs sweeping from center to left & right shoulders
					var skew = stepAngle * 0.55f;
					AddSkewedLug(st, baseR, lugH, angle, yCenter - halfW * 0.06f, yCenter - halfW * 0.88f, -skew, lugArc * 0.72f);
					AddSkewedLug(st, baseR, lugH, angle + stepAngle * 0.5f, yCenter + halfW * 0.06f, yCenter + halfW * 0.88f, -skew, lugArc * 0.72f);
					break;
				}
				case WheelTreadStyle.MonsterPaddle:
				{
					// Deep staggered paddle/chevron bars spanning wide monster footprint
					var skew = stepAngle * 0.38f;
					AddSkewedLug(st, baseR, lugH, angle, yCenter - halfW * 0.02f, yCenter - halfW * 0.90f, -skew, lugArc * 0.80f);
					AddSkewedLug(st, baseR, lugH, angle + stepAngle * 0.5f, yCenter + halfW * 0.02f, yCenter + halfW * 0.90f, -skew, lugArc * 0.80f);
					break;
				}
				case WheelTreadStyle.OffRoadKnobs:
				{
					// Aggressive staggered shoulder & center blocks
					var side = (i & 1) == 0 ? 1f : -1f;
					AddLugBlock(st, baseR, lugH, angle, lugArc * 0.88f, yCenter - halfW * 0.88f, yCenter - halfW * 0.36f);
					AddLugBlock(st, baseR, lugH, angle + stepAngle * 0.5f, lugArc * 0.88f, yCenter + halfW * 0.36f, yCenter + halfW * 0.88f);
					AddLugBlock(st, baseR, lugH, angle + side * stepAngle * 0.2f, lugArc * 0.72f, yCenter - halfW * 0.20f, yCenter + halfW * 0.20f);
					break;
				}
				case WheelTreadStyle.SportDirectional:
				{
					// Low-profile twin ribs with angled shoulder cuts
					var skew = stepAngle * 0.25f;
					AddSkewedLug(st, baseR, lugH, angle, yCenter - halfW * 0.10f, yCenter - halfW * 0.78f, -skew, lugArc);
					AddSkewedLug(st, baseR, lugH, angle, yCenter + halfW * 0.10f, yCenter + halfW * 0.78f, -skew, lugArc);
					break;
				}
				case WheelTreadStyle.DualHighway:
				{
					// Heavy highway ribs with crisp shoulder blocks
					AddLugBlock(st, baseR, lugH, angle, lugArc, yCenter - halfW * 0.80f, yCenter - halfW * 0.22f);
					AddLugBlock(st, baseR, lugH, angle, lugArc, yCenter + halfW * 0.22f, yCenter + halfW * 0.80f);
					break;
				}
				case WheelTreadStyle.KartSemiSlick:
				{
					// Subtle wide racing sipes around shoulders only
					AddLugBlock(st, baseR, lugH, angle, lugArc * 1.1f, yCenter - halfW * 0.72f, yCenter + halfW * 0.72f);
					break;
				}
				default:
				{
					// Standard passenger car tire: three-rib staggered block tread
					AddLugBlock(st, baseR, lugH, angle, lugArc, yCenter - halfW * 0.78f, yCenter - halfW * 0.30f);
					AddLugBlock(st, baseR, lugH, angle + stepAngle * 0.5f, lugArc, yCenter - halfW * 0.16f, yCenter + halfW * 0.16f);
					AddLugBlock(st, baseR, lugH, angle, lugArc, yCenter + halfW * 0.30f, yCenter + halfW * 0.78f);
					break;
				}
			}
		}
	}

	private static ArrayMesh BuildRimMesh(WheelSpec spec)
	{
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);

		var tireBaseR = MathF.Max(0.05f, spec.Radius - spec.LugHeight);
		var rimR = tireBaseR * spec.RimRadiusRatio;
		var hubR = rimR * Math.Clamp(spec.HubRadiusRatio * 1.85f, 0.22f, 0.42f);

		if (spec.Archetype is WheelArchetype.DualTire)
		{
			var gap = spec.Width * spec.DualGapRatio;
			var singleWidth = (spec.Width - gap) * 0.5f;
			var offset = (singleWidth + gap) * 0.5f;
			// Central spacer axle barrel linking both dual rims
			AddCylinder(st, hubR * 1.15f, -offset, +offset, 12);
			AddRimFace(st, spec, rimR, hubR, -offset, singleWidth, -1f);
			AddRimFace(st, spec, rimR, hubR, +offset, singleWidth, +1f);
			AddRimBarrel(st, rimR, -offset - singleWidth * 0.40f, -offset + singleWidth * 0.40f, spec.RadialSegments);
			AddRimBarrel(st, rimR, +offset - singleWidth * 0.40f, +offset + singleWidth * 0.40f, spec.RadialSegments);
		}
		else
		{
			var halfW = spec.Width * 0.5f;
			var barrelHalf = halfW * 0.80f;
			AddRimBarrel(st, rimR, -barrelHalf, +barrelHalf, spec.RadialSegments);
			AddRimFace(st, spec, rimR, hubR, 0f, spec.Width, +1f);
			AddRimFace(st, spec, rimR, hubR, 0f, spec.Width, -1f);

			if (spec.HasBrakeDisc)
				AddCylinder(st, rimR * 0.72f, -halfW * 0.14f, +halfW * 0.14f, 14);
		}

		st.GenerateNormals();
		st.Index();
		var mesh = st.Commit();
		if (mesh.GetSurfaceCount() > 0)
			mesh.SurfaceSetMaterial(0, GetRimMaterial(spec.Archetype));
		return mesh;
	}

	private static void AddRimFace(SurfaceTool st, WheelSpec spec, float rimR, float hubR, float yCenter, float width, float side)
	{
		var halfW = width * 0.5f;
		var faceY = yCenter + side * (halfW * (spec.RimStyle is WheelRimStyle.DeepMonsterBeadlock ? 0.52f : 0.70f));
		var spokeThick = MathF.Max(0.025f, width * 0.12f);
		var spokeWidth = rimR * (spec.RimStyle is WheelRimStyle.HeavyTractorSteel ? 0.28f : 0.15f);

		// Center hub cap cylinder
		AddCylinder(st, hubR, faceY - side * spokeThick * 0.7f, faceY + side * spokeThick * 0.95f, 10);

		// Distinct spoke configurations
		var spokeCount = spec.SpokeCount;
		for (var i = 0; i < spokeCount; i++)
		{
			var a = MathF.Tau * i / spokeCount;
			switch (spec.RimStyle)
			{
				case WheelRimStyle.TwinFiveSport:
					AddSpokeBar(st, a - 0.11f, hubR * 0.80f, rimR * 0.96f, spokeWidth * 0.55f, faceY, spokeThick);
					AddSpokeBar(st, a + 0.11f, hubR * 0.80f, rimR * 0.96f, spokeWidth * 0.55f, faceY, spokeThick);
					break;
				case WheelRimStyle.HeavyTractorSteel:
				case WheelRimStyle.DualTruckSteel:
					AddSpokeBar(st, a, hubR * 0.75f, rimR * 0.97f, spokeWidth * 1.15f, faceY, spokeThick * 1.1f);
					break;
				default:
					AddSpokeBar(st, a, hubR * 0.78f, rimR * 0.96f, spokeWidth, faceY, spokeThick);
					break;
			}
		}

		// Hub lug nuts
		var boltRingR = hubR * 0.68f;
		var boltR = MathF.Max(0.015f, rimR * 0.065f);
		var boltY = faceY + side * spokeThick * 0.95f;
		for (var i = 0; i < spec.HubBoltCount; i++)
		{
			var a = MathF.Tau * i / spec.HubBoltCount;
			var bx = MathF.Cos(a) * boltRingR;
			var bz = MathF.Sin(a) * boltRingR;
			AddBox(st, new Vector3(bx, boltY, bz), new Vector3(boltR, spokeThick * 0.55f, boltR));
		}

		// Beadlock ring bolts for Off-Road & Monster Truck
		if (spec.HasBeadlockRing)
		{
			var ringR = rimR * 0.94f;
			var beadY = yCenter + side * (halfW * 0.80f);
			var beadBolts = 10;
			var beadSize = MathF.Max(0.016f, rimR * 0.07f);
			for (var i = 0; i < beadBolts; i++)
			{
				var a = MathF.Tau * i / beadBolts;
				AddBox(st,
					new Vector3(MathF.Cos(a) * ringR, beadY, MathF.Sin(a) * ringR),
					new Vector3(beadSize, beadSize * 0.65f, beadSize));
			}
		}
	}

	private static void AddRimBarrel(SurfaceTool st, float radius, float yMin, float yMax, int segs)
	{
		if (yMin > yMax) (yMin, yMax) = (yMax, yMin);
		for (var i = 0; i < segs; i++)
		{
			var a0 = MathF.Tau * i / segs;
			var a1 = MathF.Tau * (i + 1) / segs;
			var c0 = MathF.Cos(a0);
			var s0 = MathF.Sin(a0);
			var c1 = MathF.Cos(a1);
			var s1 = MathF.Sin(a1);

			var p00 = new Vector3(c0 * radius, yMin, s0 * radius);
			var p10 = new Vector3(c1 * radius, yMin, s1 * radius);
			var p11 = new Vector3(c1 * radius, yMax, s1 * radius);
			var p01 = new Vector3(c0 * radius, yMax, s0 * radius);

			// Inner drum and two annular lips. The tyre already covers the outer wall.
			Vector3 Inset(Vector3 point) => new(point.X * .91f, point.Y, point.Z * .91f);
			AddQuad(st, Inset(p00), Inset(p01), Inset(p11), Inset(p10), Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
			AddQuad(st, p00, Inset(p00), Inset(p10), p10, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
			AddQuad(st, p01, p11, Inset(p11), Inset(p01), Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		}
	}

	private static void AddCylinder(SurfaceTool st, float radius, float yMin, float yMax, int segs)
	{
		if (yMin > yMax) (yMin, yMax) = (yMax, yMin);
		var topCenter = new Vector3(0f, yMax, 0f);
		var botCenter = new Vector3(0f, yMin, 0f);

		for (var i = 0; i < segs; i++)
		{
			var a0 = MathF.Tau * i / segs;
			var a1 = MathF.Tau * (i + 1) / segs;
			var c0 = MathF.Cos(a0);
			var s0 = MathF.Sin(a0);
			var c1 = MathF.Cos(a1);
			var s1 = MathF.Sin(a1);

			var b0 = new Vector3(c0 * radius, yMin, s0 * radius);
			var b1 = new Vector3(c1 * radius, yMin, s1 * radius);
			var t0 = new Vector3(c0 * radius, yMax, s0 * radius);
			var t1 = new Vector3(c1 * radius, yMax, s1 * radius);

			AddQuad(st, b0, b1, t1, t0, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
			AddTri(st, topCenter, t0, t1, Vector2.Zero, Vector2.Right, Vector2.Down);
			AddTri(st, botCenter, b1, b0, Vector2.Zero, Vector2.Right, Vector2.Down);
		}
	}

	private static void AddSpokeBar(SurfaceTool st, float angle, float innerR, float outerR, float halfWidth, float yCenter, float halfThick)
	{
		var dir = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
		var perp = new Vector3(-dir.Z, 0f, dir.X) * (halfWidth * 0.5f);
		var hy = new Vector3(0f, halfThick * 0.5f, 0f);

		var p0 = dir * innerR;
		var p1 = dir * outerR;

		var a = p0 - perp - hy + Vector3.Up * yCenter;
		var b = p0 + perp - hy + Vector3.Up * yCenter;
		var c = p1 + perp - hy + Vector3.Up * yCenter;
		var d = p1 - perp - hy + Vector3.Up * yCenter;

		var e = a + hy * 2f;
		var f = b + hy * 2f;
		var g = c + hy * 2f;
		var h = d + hy * 2f;

		Face(st, (a + g) * .5f, e, h, g, f, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (a + g) * .5f, a, b, c, d, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
		Face(st, (a + g) * .5f, a, e, f, b, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (a + g) * .5f, b, f, g, c, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (a + g) * .5f, c, g, h, d, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (a + g) * .5f, d, h, e, a, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
	}

	private static void AddBox(SurfaceTool st, Vector3 center, Vector3 half)
	{
		var v000 = center + new Vector3(-half.X, -half.Y, -half.Z);
		var v100 = center + new Vector3(half.X, -half.Y, -half.Z);
		var v110 = center + new Vector3(half.X, half.Y, -half.Z);
		var v010 = center + new Vector3(-half.X, half.Y, -half.Z);
		var v001 = center + new Vector3(-half.X, -half.Y, half.Z);
		var v101 = center + new Vector3(half.X, -half.Y, half.Z);
		var v111 = center + new Vector3(half.X, half.Y, half.Z);
		var v011 = center + new Vector3(-half.X, half.Y, half.Z);

		Face(st, center, v010, v011, v111, v110, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, center, v000, v100, v101, v001, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
		Face(st, center, v001, v101, v111, v011, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
		Face(st, center, v100, v000, v010, v110, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
		Face(st, center, v101, v100, v110, v111, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
		Face(st, center, v000, v001, v011, v010, Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down);
	}

	private static void AddLugBlock(SurfaceTool st, float baseR, float height, float angle, float arc, float y0, float y1) =>
		AddSkewedLug(st, baseR, height, angle, y0, y1, 0f, arc);

	private static void AddSkewedLug(SurfaceTool st, float baseR, float height, float angle0, float y0, float y1, float angleDelta, float arc)
	{
		var rIn = baseR - height * .16f;
		var rOut = baseR + height;
		var hArc = arc * 0.5f;

		var a0L = angle0 - hArc;
		var a0R = angle0 + hArc;
		var a1L = angle0 + angleDelta - hArc;
		var a1R = angle0 + angleDelta + hArc;

		var b0L = Cyl(rIn, a0L, y0);
		var b0R = Cyl(rIn, a0R, y0);
		var b1L = Cyl(rIn, a1L, y1);
		var b1R = Cyl(rIn, a1R, y1);

		var t0L = Cyl(rOut, a0L, y0);
		var t0R = Cyl(rOut, a0R, y0);
		var t1L = Cyl(rOut, a1L, y1);
		var t1R = Cyl(rOut, a1R, y1);

		// Outer tread cap
		Face(st, (b0L+b1L+b0R+b1R+t0L+t1L+t0R+t1R) * .125f, t0L, t1L, t1R, t0R, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		// Side faces
		Face(st, (b0L+b1L+b0R+b1R+t0L+t1L+t0R+t1R) * .125f, b0L, t0L, t1L, b1L, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (b0L+b1L+b0R+b1R+t0L+t1L+t0R+t1R) * .125f, b1R, t1R, t0R, b0R, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		// Leading & trailing end caps
		Face(st, (b0L+b1L+b0R+b1R+t0L+t1L+t0R+t1R) * .125f, b0R, t0R, t0L, b0L, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
		Face(st, (b0L+b1L+b0R+b1R+t0L+t1L+t0R+t1R) * .125f, b1L, t1L, t1R, b1R, Vector2.Zero, Vector2.Down, Vector2.One, Vector2.Right);
	}

	private static Vector3 Cyl(float radius, float angle, float y) =>
		new(MathF.Cos(angle) * radius, y, MathF.Sin(angle) * radius);

	// Godot front faces are clockwise. Mirrored chevrons have opposite axial spans.
	private static void Face(SurfaceTool st, Vector3 inside, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
		Vector2 u, Vector2 v, Vector2 w, Vector2 x)
	{
		if ((b-a).Cross(c-a).Dot(a-inside) > 0) AddQuad(st,a,d,c,b,u,x,w,v);
		else AddQuad(st,a,b,c,d,u,v,w,x);
	}

	private static void AddQuad(
		SurfaceTool st,
		Vector3 a, Vector3 b, Vector3 c, Vector3 d,
		Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
	{
		AddTri(st, a, b, c, uvA, uvB, uvC);
		AddTri(st, a, c, d, uvA, uvC, uvD);
	}

	private static void AddTri(
		SurfaceTool st,
		Vector3 a, Vector3 b, Vector3 c,
		Vector2 uvA, Vector2 uvB, Vector2 uvC)
	{
		st.SetUV(uvA);
		st.AddVertex(a);
		st.SetUV(uvB);
		st.AddVertex(b);
		st.SetUV(uvC);
		st.AddVertex(c);
	}
}
