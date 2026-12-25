using EnsembleRoot.Scripts.Assets.Wheels;
using Godot;

namespace EnsembleRoot.Tooling.Tools;

/// <summary>Enabled symmetry mirror axes in local plot grid space.</summary>
[Flags]
public enum SymmetryAxes : byte
{
	None = 0,
	X = 1 << 0,
	Y = 1 << 1,
	Z = 1 << 2
}

/// <summary>Single placement candidate produced by symmetry mirroring.</summary>
public readonly record struct PlacementTransform(Vector3 Position, Quaternion Rotation);

/// <summary>
///     Pure C# symmetry solver for mirroring blocks, wheels, suspensions, motors, and servos
///     across configurable X/Y/Z planes in local plot grid coordinates.
///     Preserves right-handed quaternions and avoids accidentally inverting spin/forward polarity
///     on asymmetric mechanical parts.
/// </summary>
public static class SymmetryHelper
{
	private const float PositionEpsilon = 0.001f;

	// Asymmetric mechanical parts whose forward/spin direction should not be accidentally flipped
	private static readonly HashSet<int> MechanicalDirectionalAssetIds =
	[
		12, // Suspension
		13, // Motor
		14, // Seat
		15, // Servo
		16, // Free Hinge
		20, // Piston
		23  // Hover Thruster
	];

	public static bool IsMechanicalDirectional(int assetId) => MechanicalDirectionalAssetIds.Contains(assetId);

	/// <summary>
	///     Computes the original placement plus all unique mirrored placements for the active axes.
	///     Returns between 1 and 8 transforms depending on enabled axes and coincidence with the mirror plane.
	/// </summary>
	public static List<PlacementTransform> ComputePlacements(
		int assetId,
		Vector3 gridPosition,
		Quaternion rotation,
		SymmetryAxes axes,
		Vector3 planeOrigin)
	{
		var normRot = rotation.Normalized();
		var results = new List<PlacementTransform>(8) { new(gridPosition, normRot) };

		if (axes is SymmetryAxes.None)
			return results;

		var isWheel = WheelCatalog.IsWheelAsset(assetId);
		var isMech = IsMechanicalDirectional(assetId);

		var xs = (axes & SymmetryAxes.X) != 0 ? new[] { false, true } : new[] { false };
		var ys = (axes & SymmetryAxes.Y) != 0 ? new[] { false, true } : new[] { false };
		var zs = (axes & SymmetryAxes.Z) != 0 ? new[] { false, true } : new[] { false };

		foreach (var fx in xs)
		foreach (var fy in ys)
		foreach (var fz in zs)
		{
			if (!fx && !fy && !fz)
				continue;

			var mirroredPos = new Vector3(
				fx ? planeOrigin.X * 2f - gridPosition.X : gridPosition.X,
				fy ? planeOrigin.Y * 2f - gridPosition.Y : gridPosition.Y,
				fz ? planeOrigin.Z * 2f - gridPosition.Z : gridPosition.Z);

			// Skip duplicates that lie directly on the mirror plane
			if (results.Any(existing => existing.Position.DistanceSquaredTo(mirroredPos) < PositionEpsilon * PositionEpsilon))
				continue;

			var mirroredRot = MirrorRotation(normRot, fx, fy, fz, isWheel, isMech);
			results.Add(new PlacementTransform(mirroredPos, mirroredRot));
		}

		return results;
	}

	/// <summary>
	///     Computes a valid right-handed mirrored quaternion without producing inverted normals or
	///     accidentally reversing motor/servo spin direction.
	/// </summary>
	public static Quaternion MirrorRotation(
		Quaternion rotation,
		bool mirrorX,
		bool mirrorY,
		bool mirrorZ,
		bool isWheel,
		bool isMechanicalDirectional)
	{
		var basis = new Basis(rotation.Normalized());
		var x = basis.X;
		var y = basis.Y;
		var z = basis.Z;

		// Wheels: mirror the local Y axle outward so left/right wheels match cleanly
		if (isWheel)
		{
			y = MirrorVector(y, mirrorX, mirrorY, mirrorZ).Normalized();
			var refForward = MirrorVector(z, mirrorX, mirrorY, mirrorZ);
			if (MathF.Abs(refForward.Dot(y)) > 0.99f)
				refForward = MirrorVector(x, mirrorX, mirrorY, mirrorZ);
			x = y.Cross(refForward).Normalized();
			z = x.Cross(y).Normalized();
			return new Basis(x, y, z).Orthonormalized().GetRotationQuaternion();
		}

		// Asymmetric mechanical parts (Motor, Servo, Seat, Piston, Suspension, Thruster):
		// Mirror placement position while preserving forward/spin polarity on the primary axis.
		if (isMechanicalDirectional)
		{
			// For lateral X mirroring, flip only if the shaft/hub faces sideways along X
			if (mirrorX && MathF.Abs(y.X) > 0.7f)
			{
				y = new Vector3(-y.X, y.Y, y.Z).Normalized();
				var upRef = MathF.Abs(z.Dot(y)) > 0.95f ? x : z;
				x = y.Cross(upRef).Normalized();
				z = x.Cross(y).Normalized();
				return new Basis(x, y, z).Orthonormalized().GetRotationQuaternion();
			}

			return rotation.Normalized();
		}

		// Standard symmetric blocks/wedges: reflect basis vectors and re-orthogonalize right-handedly
		var mFwd = MirrorVector(z, mirrorX, mirrorY, mirrorZ).Normalized();
		var mUp = MirrorVector(y, mirrorX, mirrorY, mirrorZ).Normalized();
		if (MathF.Abs(mFwd.Dot(mUp)) > 0.99f)
			return rotation.Normalized();

		var mRight = mUp.Cross(mFwd).Normalized();
		mFwd = mRight.Cross(mUp).Normalized();
		return new Basis(mRight, mUp, mFwd).Orthonormalized().GetRotationQuaternion();
	}

	private static Vector3 MirrorVector(Vector3 v, bool mx, bool my, bool mz) =>
		new(mx ? -v.X : v.X, my ? -v.Y : v.Y, mz ? -v.Z : v.Z);
}
