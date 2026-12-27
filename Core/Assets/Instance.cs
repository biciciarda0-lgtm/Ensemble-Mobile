using System.Globalization;
using System.Numerics;
using EnsembleCoreRoot.Api.Assets;

namespace EnsembleCoreRoot.Assets;

/// <inheritdoc />
public interface IFieldPose
{
	void SetFieldPose(Vector3 position, Quaternion rotation);
}

internal sealed class Instance(IAsset asset, Vector3 position, Quaternion rotation) : IInstance, IFieldPose
{
	public int Id { get; internal set; }

	public IAsset Asset { get; } = asset;
	public IProperties Properties { get; } = new Properties(asset.Properties);

	public Vector3 Position { get; private set; } = position;
	public Quaternion Rotation { get; private set; } = rotation;
	void IFieldPose.SetFieldPose(Vector3 p, Quaternion q)
	{
		Position = p;
		Rotation = q;
	}

	public override string ToString() =>
		string.Create(
			CultureInfo.InvariantCulture,
			$"Instance(instanceId={Id}, assetId={Asset.Id}, position={Position}, rotation={Rotation}, " +
			$"properties={Properties})");
}
