using Godot;

namespace WTField;

[GlobalClass]
public partial class Pickup : Area2D
{
	[Export] public PickupConfig Config { get; set; }

	private const double Lifetime = 3;
	private const double BlinkDuration = 1;
	private const double BlinkInterval = 0.1;
	private Sprite2D sprite;
	private AudioManager audio;
	private bool collected;
	private double age;

	public override void _Ready()
	{
		sprite = GetNode<Sprite2D>("Sprite2D");
		audio = GetNode<AudioManager>("/root/AudioManager");
		if (Config != null)
			sprite.Texture = Config.IconTexture;
		BodyEntered += OnBodyEntered;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (collected || IsQueuedForDeletion())
			return;
		age += delta;
		if (age >= Lifetime)
		{
			Hide();
			QueueFree();
			return;
		}
		// Only blink the sprite so collisions still work.
		double blinkTime = age - (Lifetime - BlinkDuration);
		if (blinkTime >= 0)
			sprite.Visible = (int)(blinkTime / BlinkInterval) % 2 == 0;
	}

	public void OnBodyEntered(Node2D body)
	{
		if (collected || IsQueuedForDeletion() || body is not Player player || !player.ApplyPickup(Config))
			return;
		collected = true;
		audio.PlaySfx("pickup");
		Hide();
		QueueFree();
	}
}
