using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Assets.Components;
using EnsembleRoot.Scripts.Assets.Wheels;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>
///     Generates and caches crisp 3D thumbnails of real build assets using a single reused
///     offscreen SubViewport. Renders at most one queued asset per frame and never re-renders
///     cached entries, keeping mobile GPU & memory usage minimal.
/// </summary>
internal sealed class PartThumbnailCache : IDisposable
{
	private const int ThumbnailSize = 128;

	private readonly Dictionary<int, Texture2D> _cache = [];
	private readonly Queue<int> _pendingQueue = [];
	private readonly HashSet<int> _queuedSet = [];
	private readonly Node _host;

	private SubViewport? _viewport;
	private Node3D? _stage;
	private Camera3D? _camera;
	private Node? _currentModel;
	private int _currentAssetId = -1;
	private int _waitFrames;

	public event Action<int, Texture2D>? ThumbnailReady;

	public PartThumbnailCache(Node host) => _host = host;

	public Texture2D? GetCached(int assetId) => _cache.GetValueOrDefault(assetId);

	public void Request(int assetId)
	{
		if (_cache.ContainsKey(assetId) || !_queuedSet.Add(assetId))
			return;

		EnsureViewport();
		_pendingQueue.Enqueue(assetId);
	}

	/// <summary>Advances the throttled 1-item-per-frame thumbnail baker.</summary>
	public void Tick()
	{
		if (_suspended) return;
		if (_restartAfterResume)
		{
			// Wait for the first post-resume draw before requesting a fresh image.
			if ((ulong)Engine.GetFramesDrawn() == _resumeDraw) return;
			_restartAfterResume = false;
			if (_currentAssetId >= 0 && _viewport is not null)
			{
				_viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
				_waitFrames = 2;
				return;
			}
		}
		if (_currentAssetId < 0 && _pendingQueue.Count == 0)
			return;
		if (_viewport is null || _stage is null || _camera is null)
			return;

		if (_currentAssetId >= 0)
		{
			_waitFrames--;
			if (_waitFrames > 0)
				return;

			using var image = _viewport.GetTexture()?.GetImage();
			if (image is not null && !image.IsEmpty())
			{
				var tex = ImageTexture.CreateFromImage(image);
				_cache[_currentAssetId] = tex;
				ThumbnailReady?.Invoke(_currentAssetId, tex);
			}

			ClearCurrentModel();
			_queuedSet.Remove(_currentAssetId);
			_currentAssetId = -1;
			return;
		}

		if (_pendingQueue.Count == 0)
			return;

		var nextId = _pendingQueue.Dequeue();
		if (_cache.ContainsKey(nextId))
		{
			_queuedSet.Remove(nextId);
			return;
		}

		var packed = GAssetManager.GetPackedOrNull(nextId);
		if (packed is null)
		{
			_queuedSet.Remove(nextId);
			return;
		}

		var instance = packed.Instantiate<Node3D>();
		instance.ProcessMode = Node.ProcessModeEnum.Disabled;
		if (instance is CollisionObject3D col)
		{
			col.CollisionLayer = 0;
			col.CollisionMask = 0;
		}

		_stage.AddChild(instance);

		var handle = instance as AssetHandle;
		for (var i = 0; i < instance.GetChildCount(); i++)
			if (instance.GetChild(i) is WheelVisual wheel)
				wheel.Apply();
		for (var i = 0; i < instance.GetChildCount(); i++)
		{
			var child = instance.GetChild(i);
			if (handle is not null && child is Paintable paintable)
				paintable.PaintDefaults(handle);
		}

		FrameCamera(nextId, instance);
		_currentModel = instance;
		_currentAssetId = nextId;
		_waitFrames = 2; // Let Godot's SubViewport render one clean frame
		_viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
	}

	private bool _suspended, _restartAfterResume;
	private ulong _resumeDraw;

	public void SetSuspended(bool suspended)
	{
		if (_suspended == suspended) return;
		_suspended = suspended;
		if (suspended)
		{
			if (_viewport is not null)
				_viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
			return;
		}
		_resumeDraw = (ulong)Engine.GetFramesDrawn();
		_restartAfterResume = true;
	}

	private void FrameCamera(int assetId, Node3D model)
	{
		if (_camera is null)
			return;

		var bounds = GAssetManager.GetBoundary(assetId);
		var size = bounds.Size;
		var maxDim = MathF.Max(0.5f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)));
		var center = bounds.GetCenter();

		// Isometric 3/4 view angle; tilt tires slightly so tread + rim face both read clearly
		var dist = maxDim * 1.95f;
		var dir = WheelCatalog.IsTireAsset(assetId)
			? new Vector3(0.68f, 0.72f, 0.65f).Normalized()
			: new Vector3(0.75f, 0.56f, 0.78f).Normalized();

		model.Position = -center;
		_camera.Position = dir * dist;
		_camera.LookAt(Vector3.Zero, Vector3.Up);
	}

	private void EnsureViewport()
	{
		if (_viewport is not null && GodotObject.IsInstanceValid(_viewport))
			return;

		_viewport = new SubViewport
		{
			Name = "ThumbnailViewport",
			Size = new Vector2I(ThumbnailSize, ThumbnailSize),
			OwnWorld3D = true,
			TransparentBg = true,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
			Msaa3D = Viewport.Msaa.Disabled
		};

		var world = new Node3D { Name = "ThumbWorld" };
		_viewport.AddChild(world);

		var keyLight = new DirectionalLight3D
		{
			LightEnergy = 1.45f,
			RotationDegrees = new Vector3(-42f, 38f, 0f),
			ShadowEnabled = false
		};
		world.AddChild(keyLight);

		var fillLight = new DirectionalLight3D
		{
			LightEnergy = 0.55f,
			LightColor = new Color(0.78f, 0.86f, 1.0f),
			RotationDegrees = new Vector3(25f, -135f, 0f),
			ShadowEnabled = false
		};
		world.AddChild(fillLight);

		var env = new WorldEnvironment
		{
			Environment = new Godot.Environment
			{
				AmbientLightSource = Godot.Environment.AmbientSource.Color,
				AmbientLightColor = new Color(0.55f, 0.58f, 0.64f),
				AmbientLightEnergy = 0.65f
			}
		};
		world.AddChild(env);

		_camera = new Camera3D
		{
			Fov = 36f,
			Near = 0.05f,
			Far = 60f,
			Current = true
		};
		world.AddChild(_camera);

		_stage = new Node3D { Name = "Stage" };
		world.AddChild(_stage);

		_host.AddChild(_viewport);
	}

	private void ClearCurrentModel()
	{
		if (_currentModel is not null && GodotObject.IsInstanceValid(_currentModel))
			_currentModel.QueueFree();
		_currentModel = null;
	}

	public void Dispose()
	{
		ClearCurrentModel();
		_pendingQueue.Clear();
		_queuedSet.Clear();
		_cache.Clear();

		if (_viewport is not null && GodotObject.IsInstanceValid(_viewport))
			_viewport.QueueFree();
		_viewport = null;
		_stage = null;
		_camera = null;
	}
}
