using Godot;
using System.Collections.Generic;

namespace WTField;

[GlobalClass]
public partial class Enemy : CharacterBody2D
{
	[Signal] public delegate void DiedEventHandler(Enemy enemy);

	[Export] public EnemyConfig Config { get; set; }
	public int CurrentHp { get; private set; }
	public bool IsDead { get; private set; }
	public Player Target { get; set; }
	public EnemyDirector Director { get; set; }
	internal List<Vector2> Waypoints { get; } = new();
	internal double RepathRemaining { get; set; }

	private AnimatedSprite2D _sprite;
	private Area2D _sensor;
	private CollisionShape2D _collision;
	private AudioManager _audio;

	public override void _Ready()
	{
		_audio = GetNode<AudioManager>("/root/AudioManager");
		_sprite = GetNode<AnimatedSprite2D>("BodySprite");
		_sensor = GetNode<Area2D>("ContactSensor");
		_collision = GetNode<CollisionShape2D>("CollisionShape2D");
		Config ??= GD.Load<EnemyConfig>("res://resources/config/enemy_normal.tres");
		CurrentHp = Config.MaxHp;
		var shape = new CircleShape2D { Radius = Config.CollisionRadius };
		_collision.Shape = shape;
		_sensor.GetNode<CollisionShape2D>("CollisionShape2D").Shape = shape;
		_sprite.SpriteFrames = Config.GetSpriteFrames();
		_sprite.Play("move");
		_sprite.AnimationFinished += OnAnimationFinished;
		AddToGroup("enemies");
	}

	public override void _PhysicsProcess(double delta)
	{
		if (IsDead) return;
		var direction = Vector2.Zero;
		if (IsInstanceValid(Target) && !Target.IsDead)
			direction = IsInstanceValid(Director)
				? Director.GetMovementDirection(this, delta)
				: GlobalPosition.DirectionTo(Target.GlobalPosition);
		Velocity = direction * Config.MoveSpeed;
		MoveAndSlide();
		if (Velocity.LengthSquared() > 0.01f)
		{
			if (Mathf.Abs(Velocity.X) > 0.01f) _sprite.FlipH = Velocity.X < 0;
			_sprite.Play("move");
		}
		else
			_sprite.Pause();
		foreach (var body in _sensor.GetOverlappingBodies())
			if (body is Player player) player.TakeDamage(1);
	}

	public bool TakeDamage(int amount)
	{
		if (IsDead || amount <= 0) return false;
		CurrentHp = Mathf.Max(CurrentHp - amount, 0);
		if (CurrentHp > 0) return true;
		IsDead = true;
		Velocity = Vector2.Zero;
		CollisionLayer = 0;
		_collision.SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
		_sensor.SetDeferred(Area2D.PropertyName.Monitoring, false);
		_sprite.Play("death");
		_audio.PlaySfx("enemy_death");
		EmitSignal(SignalName.Died, this);
		return true;
	}

	private void OnAnimationFinished()
	{
		if (IsDead) QueueFree();
	}
}
