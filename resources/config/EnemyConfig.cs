using Godot;

namespace WTField;

[GlobalClass]
public partial class EnemyConfig : Resource
{
	[Export] public string DisplayName { get; set; } = "普通源石虫";
	[Export] public int MaxHp { get; set; } = 4;
	[Export] public float MoveSpeed { get; set; } = 40;
	[Export] public double SpawnWeight { get; set; } = 0.6;
	[Export] public float CollisionRadius { get; set; } = 6;
	[Export] public int AnimationRow { get; set; } = 1;
	[Export] public double AnimationFps { get; set; } = 8;
	[Export(PropertyHint.Range, "0,1")] public double DropChance { get; set; } = 0.2;
	[Export] public Vector3 DropWeights { get; set; } = new(0.5f, 0.5f, 0);
	[Export] public bool Explodes { get; set; }

	private SpriteFrames _frames;

	public PickupConfig ChoosePickup(double roll)
	{
		double total = (double)DropWeights.X + DropWeights.Y + DropWeights.Z;
		double point = System.Math.Clamp(roll, 0, 0.999999) * total;
		string name = point < DropWeights.X ? "speed" : point < (double)DropWeights.X + DropWeights.Y ? "rapid" : "spiral";
		return GD.Load<PickupConfig>($"res://resources/config/pickup_{name}.tres");
	}

	public SpriteFrames GetSpriteFrames()
	{
		if (_frames != null) return _frames;
		var sheet = GD.Load<Texture2D>("res://resources/texture/源石虫.png");
		AtlasTexture Frame(int col, int row) => new() { Atlas = sheet, Region = new Rect2(col * 32, row * 32, 32, 32) };
		_frames = new SpriteFrames();
		_frames.RemoveAnimation("default");
		_frames.AddAnimation("move");
		_frames.SetAnimationSpeed("move", AnimationFps);
		for (int column = 0; column < 3; column++)
			_frames.AddFrame("move", Frame(column, AnimationRow));
		_frames.AddAnimation("death");
		_frames.SetAnimationLoop("death", false);
		_frames.SetAnimationSpeed("death", 10);
		for (int row = 4; row < 6; row++)
			for (int column = 0; column < 3; column++)
				_frames.AddFrame("death", Frame(column, row));
		return _frames;
	}
}
