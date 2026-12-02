using System;
using Godot;

namespace WTField;

[GlobalClass]
public partial class Player : CharacterBody2D
{
	[Signal] public delegate void HealthChangedEventHandler(int currentHp, int maxHp);
	[Signal] public delegate void DiedEventHandler();

	[Export] public int MaxHp { get; set; } = 3;
	[Export] public double InvulnerabilityDuration { get; set; } = 1;
	[Export] public float MoveSpeed { get; set; } = 120;
	[Export] public double FireInterval { get; set; } = 0.18;
	[Export] public float BulletSpawnDistance { get; set; } = 18;

	public int CurrentHp { get; private set; } = 3;
	public bool IsDead { get; private set; }
	public double InvulnerabilityRemaining { get; private set; }
	public AnimatedSprite2D BodySprite { get; private set; }
	public AnimatedSprite2D ArmedEffectSprite { get; private set; }
	public Timer ShootingTimer { get; private set; }
	public BuffController BuffController { get; private set; }
	public string FacingSuffix { get; private set; } = "right";
	public double RapidFireRateMultiplier { get; private set; } = 1;
	public double FormFireRateMultiplier { get; private set; } = 1;
	public FormMode CurrentFormMode { get; private set; }
	public ShotMode CurrentShotPattern { get; private set; }
	public double SpiralPhase { get; private set; }

	private const float FootstepDistance = 32;
	private PackedScene bulletScene;
	private AudioManager audio;
	private float footstepDistance;

	public override void _Ready()
	{
		bulletScene = GD.Load<PackedScene>("res://scene/bullet.tscn");
		audio = GetNode<AudioManager>("/root/AudioManager");
		BodySprite = GetNode<AnimatedSprite2D>("BodySprite");
		ArmedEffectSprite = GetNode<AnimatedSprite2D>("ArmedEffectSprite");
		ShootingTimer = GetNode<Timer>("ShootingTimer");
		BuffController = GetNode<BuffController>("BuffController");
		CurrentHp = MaxHp;
		AddToGroup("players");
		ShootingTimer.OneShot = true;
		ShootingTimer.WaitTime = GetEffectiveFireInterval();
		BuffController.EffectsChanged += OnBuffEffectsChanged;
		OnBuffEffectsChanged();
	}

	public bool ApplyPickup(PickupConfig config) => !IsDead && BuffController.ApplyPickup(config);

	public bool TakeDamage(int amount)
	{
		if (IsDead || amount <= 0 || InvulnerabilityRemaining > 0)
			return false;
		CurrentHp = Math.Max(CurrentHp - amount, 0);
		InvulnerabilityRemaining = InvulnerabilityDuration;
		EmitSignal(SignalName.HealthChanged, CurrentHp, MaxHp);
		if (CurrentHp == 0)
		{
			IsDead = true;
			Velocity = Vector2.Zero;
			ShootingTimer.Stop();
			EmitSignal(SignalName.Died);
		}
		else
			audio.PlaySfx("player_hurt");
		return true;
	}

	private void OnBuffEffectsChanged()
	{
		bool wasSpiral = CurrentShotPattern == ShotMode.Spiral;
		RapidFireRateMultiplier = BuffController.RapidFireRateMultiplier;
		FormFireRateMultiplier = BuffController.FormFireRateMultiplier;
		CurrentFormMode = BuffController.PlayerFormMode;
		CurrentShotPattern = BuffController.ShotPattern;
		if (!wasSpiral && CurrentShotPattern == ShotMode.Spiral)
			SpiralPhase = 0;
		UpdateAnimation();
		UpdateArmedEffect();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (IsDead)
			return;
		InvulnerabilityRemaining = Math.Max(InvulnerabilityRemaining - delta, 0);
		var tint = Modulate;
		tint.A = InvulnerabilityRemaining > 0 && (int)(InvulnerabilityRemaining / 0.1) % 2 == 0 ? 0.35f : 1;
		Modulate = tint;
		BuffController.Tick(delta);
		var move = Input.GetVector("move_left", "move_right", "move_up", "move_down");
		var shoot = Input.GetVector("shoot_left", "shoot_right", "shoot_up", "shoot_down");
		Velocity = move * (float)(MoveSpeed * BuffController.MoveSpeedMultiplier);
		var previous = GlobalPosition;
		MoveAndSlide();
		UpdateFootsteps(previous.DistanceTo(GlobalPosition));

		bool spiral = CurrentShotPattern == ShotMode.Spiral;
		if ((spiral || shoot != Vector2.Zero) && ShootingTimer.IsStopped() &&
			FireBullets(spiral ? Vector2.Zero : shoot.Normalized()))
			ShootingTimer.Start(GetEffectiveFireInterval());

		var facing = !spiral && shoot != Vector2.Zero ? shoot : move;
		if (facing != Vector2.Zero)
			FacingSuffix = VectorToFacingSuffix(facing);
		UpdateAnimation();
		UpdateArmedEffect();
	}

	private void UpdateFootsteps(float distance)
	{
		if (distance < 0.01f)
		{
			footstepDistance = 0;
			return;
		}
		footstepDistance += distance;
		if (footstepDistance >= FootstepDistance)
			footstepDistance = audio.PlaySfx("footstep") ? footstepDistance % FootstepDistance : FootstepDistance;
	}

	private void UpdateAnimation()
	{
		string prefix = CurrentFormMode == FormMode.Armed ? "armed" : "normal";
		string animation = $"{prefix}_{FacingSuffix}";
		if (!BodySprite.SpriteFrames.HasAnimation(animation))
		{
			string fallback = $"normal_{FacingSuffix}";
			if (!BodySprite.SpriteFrames.HasAnimation(fallback))
			{
				GD.PushWarning($"Missing player animation: {animation}");
				return;
			}
			animation = fallback;
		}
		if (BodySprite.Animation != animation)
			BodySprite.Play(animation);
	}

	private void UpdateArmedEffect()
	{
		ArmedEffectSprite.Visible = CurrentFormMode == FormMode.Armed;
		if (ArmedEffectSprite.Visible && ArmedEffectSprite.SpriteFrames.HasAnimation("default") &&
			(ArmedEffectSprite.Animation != "default" || !ArmedEffectSprite.IsPlaying()))
			ArmedEffectSprite.Play("default");
	}

	public bool FireBullets(Vector2 shootDirection)
	{
		if (IsDead)
			return false;
		bool spiral = CurrentShotPattern == ShotMode.Spiral;
		var direction = spiral ? Vector2.Right.Rotated((float)SpiralPhase) : shootDirection;
		if (direction == Vector2.Zero)
			return false;
		var parent = GetTree().CurrentScene ?? GetParent();
		if (parent == null)
		{
			GD.PushError("Could not find a parent for the bullet.");
			return false;
		}
		var bullet = bulletScene.Instantiate<Bullet>();
		parent.AddChild(bullet);
		bullet.Setup(direction);
		bullet.GlobalPosition = GlobalPosition + bullet.Direction * BulletSpawnDistance;
		audio.PlaySfx("shot");
		if (spiral)
			SpiralPhase = (SpiralPhase + Math.PI / 6) % Math.Tau;
		return true;
	}

	public double GetEffectiveFireInterval() =>
		Math.Max(FireInterval, 0.01) / RapidFireRateMultiplier / FormFireRateMultiplier;

	private static string VectorToFacingSuffix(Vector2 direction)
	{
		if (Math.Abs(direction.X) >= Math.Abs(direction.Y))
			return direction.X > 0 ? "right" : "left";
		return direction.Y > 0 ? "down" : "up";
	}
}
