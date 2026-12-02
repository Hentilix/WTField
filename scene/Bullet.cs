using Godot;

namespace WTField;

[GlobalClass]
public partial class Bullet : Area2D
{
	[Export] public float Speed { get; set; } = 320;
	[Export] public double MaxLifetime { get; set; } = 2;
	[Export] public int Damage { get; set; } = 1;
	public Vector2 Direction { get; set; } = Vector2.Right;
	public double RemainingLifetime { get; set; }
	private bool _consumed;
	private Shape2D _shape;

	public override void _Ready()
	{
		RemainingLifetime = MaxLifetime;
		_shape = GetNode<CollisionShape2D>("CollisionShape2D").Shape;
	}

	public void Setup(Vector2 initialDirection)
	{
		if (initialDirection != Vector2.Zero)
			Direction = initialDirection.Normalized();
		Rotation = Direction.Angle();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_consumed || IsQueuedForDeletion()) return;
		Vector2 motion = Direction * Speed * (float)delta;
		var query = new PhysicsShapeQueryParameters2D {
			Shape = _shape, Transform = GlobalTransform, CollisionMask = 1 | 4,
			CollideWithAreas = false, Margin = 0.001f
		};
		var space = GetWorld2D().DirectSpaceState;
		var hits = space.IntersectShape(query);
		if (hits.Count == 0 && motion != Vector2.Zero)
		{
			query.Motion = motion;
			var fractions = space.CastMotion(query);
			if (fractions[0] < 1)
			{
				query.Motion = Vector2.Zero;
				var transform = query.Transform;
				transform.Origin += motion * fractions[1] + Direction * 0.02f;
				query.Transform = transform;
				hits = space.IntersectShape(query);
				if (hits.Count == 0) { Consume(null); return; }
			}
		}
		if (hits.Count > 0)
		{
			var collider = hits[0]["collider"].AsGodotObject();
			foreach (var hit in hits)
			{
				var candidate = hit["collider"].AsGodotObject();
				if (!CanDamage(candidate)) { collider = candidate; break; }
			}
			Consume(collider);
			return;
		}
		GlobalPosition += motion;
		RemainingLifetime -= delta;
		if (RemainingLifetime <= 0) Consume(null);
	}

	private static bool CanDamage(GodotObject body) =>
		IsInstanceValid(body) && (body.HasMethod("TakeDamage") || body.HasMethod("take_damage"));

	private void Consume(GodotObject body)
	{
		_consumed = true;
		if (CanDamage(body))
			body.Call(body.HasMethod("TakeDamage") ? "TakeDamage" : "take_damage", Damage);
		QueueFree();
	}
}
