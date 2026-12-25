namespace EnsembleRoot.Scripts.Players;

/// <summary>
///     Pure C# geometry helpers for real physical crouching.
///     Preserves the player's foot contact plane so crouching lowers the head and shrinks the
///     collision capsule without sinking into or floating above the ground.
/// </summary>
public static class CrouchMath
{
	public const float CapsuleRadius = 0.313f;
	public const float StandingHeight = 1.375f;
	public const float StandingColliderCenterY = -0.188f;
	public const float StandingEyeOffsetY = 0.50f;

	public const float CrouchedHeight = 0.80f;
	public const float CrouchedEyeOffsetY = 0.02f;

	/// <summary>World Y offset of the bottom of the capsule relative to the CharacterBody3D origin.</summary>
	public const float FootBottomY = StandingColliderCenterY - StandingHeight * 0.5f;

	/// <summary>Collider center Y when crouched, keeping the capsule bottom pinned at <see cref="FootBottomY" />.</summary>
	public const float CrouchedColliderCenterY = FootBottomY + CrouchedHeight * 0.5f;

	/// <summary>Upward height difference needed to safely transition from crouched to standing.</summary>
	public const float StandClearanceDelta = StandingHeight - CrouchedHeight;

	public const float CrouchSpeedMultiplier = 0.54f;
	public const float TransitionRate = 14f;

	/// <summary>Returns capsule height for a normalized crouch blend (0 = standing, 1 = crouched).</summary>
	public static float GetCapsuleHeight(float blend)
	{
		var t = Math.Clamp(blend, 0f, 1f);
		return StandingHeight + (CrouchedHeight - StandingHeight) * t;
	}

	/// <summary>Returns capsule local center Y for a normalized crouch blend, keeping feet anchored.</summary>
	public static float GetColliderCenterY(float blend)
	{
		var height = GetCapsuleHeight(blend);
		return FootBottomY + height * 0.5f;
	}

	/// <summary>Returns camera local eye offset Y for a normalized crouch blend.</summary>
	public static float GetEyeOffsetY(float blend)
	{
		var t = Math.Clamp(blend, 0f, 1f);
		return StandingEyeOffsetY + (CrouchedEyeOffsetY - StandingEyeOffsetY) * t;
	}

	/// <summary>Returns visual mesh vertical scale ratio for a normalized crouch blend.</summary>
	public static float GetVisualScaleY(float blend) => GetCapsuleHeight(blend) / StandingHeight;

	/// <summary>Computes the center Y offset where a standing-check capsule should be tested above the feet.</summary>
	public static float GetStandingCheckCenterY() => FootBottomY + StandingHeight * 0.5f;
}
