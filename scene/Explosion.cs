using Godot;

namespace WTField;

[GlobalClass]
public partial class Explosion : Node2D
{
	private const float Radius = 32;
	private bool _detonated;

	public override void _Ready()
	{
		var sheet = GD.Load<Texture2D>("res://resources/texture/爆炸特效.png");
		var frames = new SpriteFrames();
		frames.SetAnimationLoop("default", false);
		frames.SetAnimationSpeed("default", 10);
		for (int column = 0; column < 5; column++)
			frames.AddFrame("default", new AtlasTexture { Atlas = sheet, Region = new Rect2(column * 48, 0, 48, 48) });
		var sprite = GetNode<AnimatedSprite2D>("AnimatedSprite2D");
		sprite.SpriteFrames = frames;
		sprite.AnimationFinished += QueueFree;
		sprite.Play("default");
	}

	public void Detonate()
	{
		if (_detonated) return;
		_detonated = true;
		GetNode<AudioManager>("/root/AudioManager").PlaySfx("explosion");
		foreach (Enemy enemy in GetTree().GetNodesInGroup("enemies"))
			if (!enemy.IsDead && CanReach(enemy)) enemy.TakeDamage(4);
		foreach (Player player in GetTree().GetNodesInGroup("players"))
			if (!player.IsDead && CanReach(player)) player.TakeDamage(1);
	}

	private bool CanReach(Node2D target)
	{
		if (GlobalPosition.DistanceSquaredTo(target.GlobalPosition) > Radius * Radius) return false;
		using var query = PhysicsRayQueryParameters2D.Create(GlobalPosition, target.GlobalPosition, 1);
		query.HitFromInside = true;
		return GetWorld2D().DirectSpaceState.IntersectRay(query).Count == 0;
	}
}
