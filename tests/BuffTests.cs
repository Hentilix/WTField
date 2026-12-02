using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace WTField;

public partial class BuffTests : Node
{
	private int checks;
	private int failures;

	public override void _Ready() => Callable.From(Run).CallDeferred();

	private async void Run()
	{
		try
		{
			TestController();
			await TestIntegration();
			await TestSpiralPattern();
			await TestPickupLifetime();
			await TestProjectPhysics();
		}
		catch (Exception error)
		{
			Check(false, error.ToString());
		}
		GD.Print($"Buff system: {checks} checks, {failures} failures");
		GetTree().Quit(failures == 0 ? 0 : 1);
	}

	private void Check(bool condition, string description)
	{
		checks++;
		if (!condition)
		{
			failures++;
			GD.PrintErr($"FAIL: {description}");
		}
	}

	private void Close(double actual, double expected, string description) =>
		Check(Mathf.IsEqualApprox((float)actual, (float)expected), $"{description} (expected {expected}, got {actual})");

	private static PickupConfig Config(PickupKind type, double duration, double movement = 1, double fire = 1) =>
		new()
		{
			PickupType = type,
			Duration = duration,
			MoveSpeedMultiplier = movement,
			FireRateMultiplier = fire,
			PlayerFormMode = type == PickupKind.Spiral ? FormMode.Armed : FormMode.Normal,
			ShotPattern = type == PickupKind.Spiral ? ShotMode.Spiral : ShotMode.Normal
		};

	private void TestController()
	{
		var controller = new BuffController();
		int changes = 0;
		controller.EffectsChanged += () => changes++;
		var speed = Config(PickupKind.Speed, 5, 1.5);
		var rapid = Config(PickupKind.Rapid, 3, 1, 2);
		var spiral = Config(PickupKind.Spiral, 4, 1, 2);
		Check(controller.ApplyPickup(speed), "speed is accepted");
		Close(controller.MoveSpeedMultiplier, 1.5, "speed applies immediately");
		controller.Tick(2);
		Close(controller.GetRemainingTime(PickupKind.Speed), 3, "time advances");
		Check(controller.ApplyPickup(speed), "repeated speed is accepted");
		Close(controller.GetRemainingTime(PickupKind.Speed), 5, "repeat refreshes full duration");
		Close(controller.MoveSpeedMultiplier, 1.5, "repeat does not stack strength");
		Check(changes == 2, "apply and refresh both notify consumers");
		controller.ApplyPickup(rapid);
		controller.ApplyPickup(spiral);
		Close(controller.RapidFireRateMultiplier * controller.FormFireRateMultiplier, 4, "rapid and spiral multiply");
		Check(controller.PlayerFormMode == FormMode.Armed && controller.ShotPattern == ShotMode.Spiral, "spiral enables armed form and pattern");
		controller.Tick(3);
		Close(controller.RapidFireRateMultiplier, 1, "rapid expires independently");
		Close(controller.FormFireRateMultiplier, 2, "spiral survives rapid expiry");
		Close(controller.MoveSpeedMultiplier, 1.5, "speed survives rapid expiry");
		controller.Tick(1);
		Check(controller.PlayerFormMode == FormMode.Normal && controller.ShotPattern == ShotMode.Normal, "spiral expiry restores normal form and pattern");
		Close(controller.GetRemainingTime(PickupKind.Speed), 1, "speed retains its own remaining time");
		controller.Tick(1);
		Close(controller.MoveSpeedMultiplier, 1, "speed expiry restores baseline");
		Close(speed.Duration, 5, "shared config duration is never mutated");
		Close(speed.MoveSpeedMultiplier, 1.5, "shared config strength is never mutated");
		for (int i = 0; i < 20; i++)
		{
			controller.ApplyPickup(speed);
			controller.Tick(0.1);
		}
		Close(controller.MoveSpeedMultiplier, 1.5, "many refreshes cannot drift strength");
		controller.ClearBuffs();
		Close(controller.MoveSpeedMultiplier, 1, "clear restores speed");
		Close(controller.GetRemainingTime(PickupKind.Speed), 0, "clear removes timers");
		controller.ApplyPickup(speed);
		speed.MoveSpeedMultiplier = 3;
		controller.ApplyPickup(rapid);
		Close(controller.MoveSpeedMultiplier, 1.5, "active buff keeps a snapshot of shared config");
		speed.MoveSpeedMultiplier = 1.5;
		Check(!controller.ApplyPickup(Config(PickupKind.Speed, 0)), "invalid replacement is rejected");
		Close(controller.GetRemainingTime(PickupKind.Speed), 5, "invalid replacement preserves valid buff");
		controller.Tick(-1);
		Close(controller.GetRemainingTime(PickupKind.Speed), 5, "negative delta cannot extend timers");
		controller.ApplyPickup(Config(PickupKind.Rapid, 5, 1, 2));
		controller.ApplyPickup(Config(PickupKind.Spiral, 5, 1, 2));
		controller.Tick(10);
		Close(controller.MoveSpeedMultiplier, 1, "large tick expires all buffs");
		Close(controller.RapidFireRateMultiplier * controller.FormFireRateMultiplier, 1, "same-frame expiry resets both fire multipliers");
		Check(!controller.ApplyPickup(null), "null config is rejected");
		foreach (var invalid in new[] { Config(PickupKind.Speed, 0), Config(PickupKind.Speed, -1), Config(PickupKind.Speed, 5, 0), Config(PickupKind.Rapid, 5, 1, -1), Config(PickupKind.Speed, double.NaN), Config(PickupKind.Speed, 5, double.PositiveInfinity) })
			Check(!controller.ApplyPickup(invalid), "invalid duration/multiplier is rejected");
		Close(controller.GetRemainingTime(PickupKind.Speed), 0, "invalid configs leave no state");
		controller.Free();
		var fresh = new BuffController();
		Close(fresh.MoveSpeedMultiplier, 1, "new controller has no old state");
		fresh.Free();
	}

	private Node2D AddWorld(Node2D world)
	{
		GetTree().Root.AddChild(world);
		GetTree().CurrentScene = world;
		return world;
	}

	private async Task RemoveWorld(Node2D world)
	{
		world.QueueFree();
		await Frame();
		GetTree().CurrentScene = this;
	}

	private SignalAwaiter Frame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

	private async Task PhysicsFrames(int count)
	{
		for (int i = 0; i < count; i++)
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
	}

	private SignalAwaiter WaitSeconds(double seconds) =>
		ToSignal(GetTree().CreateTimer(seconds, true), SceneTreeTimer.SignalName.Timeout);

	private static T Scene<T>(string name) where T : Node =>
		GD.Load<PackedScene>($"res://scene/{name}.tscn").Instantiate<T>();
	private static PickupConfig LoadConfig(string name) => GD.Load<PickupConfig>($"res://resources/config/pickup_{name}.tres");
	private static Player AddPlayer(Node2D world)
	{
		var player = Scene<Player>("player");
		world.AddChild(player);
		player.SetPhysicsProcess(false);
		return player;
	}

	private static Pickup AddPickup(Node2D world, PickupConfig config, Vector2 position)
	{
		var pickup = Scene<Pickup>("pickup");
		pickup.Config = config;
		pickup.Position = position;
		world.AddChild(pickup);
		return pickup;
	}

	private static int CountBullets(Node world) => world.GetChildren().Count(child => child is Bullet);
	private static int CountPickups(Node world) => world.GetChildren().Sum(child =>
		(child is Pickup ? 1 : 0) + CountPickups(child));

	private async Task TestIntegration()
	{
		var world = AddWorld(new Node2D());
		var player = AddPlayer(world);
		player.Position = new Vector2(100, 100);
		var controller = player.BuffController;
		var timer = player.ShootingTimer;
		var effect = player.ArmedEffectSprite;
		var body = player.BodySprite;
		var speed = LoadConfig("speed");
		var rapid = LoadConfig("rapid");
		var spiral = LoadConfig("spiral");
		Check(new[] { speed, rapid, spiral }.All(config => config.IconTexture != null), "all configs provide icons");
		Check(player.ApplyPickup(speed), "player accepts pickup");
		await PhysicsFrames(1);
		Input.ActionPress("move_right");
		player._PhysicsProcess(0.0);
		Input.ActionRelease("move_right");
		Close(player.Velocity.X, 180, "speed buff affects actual player movement");
		Close(player.MoveSpeed, 120, "base movement remains unchanged");
		timer.Start(0.12);
		player.ApplyPickup(rapid);
		Close(timer.TimeLeft, 0.12, "pickup preserves running cooldown");
		player.ApplyPickup(spiral);
		Close(player.GetEffectiveFireInterval(), 0.0225, "combined buffs change actual fire interval");
		Check(effect.Visible && body.Animation == "armed_right", "spiral immediately updates visuals");
		Check(player.FireBullets(Vector2.Zero), "spiral can fire without directional input");
		double phase = player.SpiralPhase;
		Check(phase > 0, "spiral shot advances phase");
		player.ApplyPickup(spiral);
		Close(player.SpiralPhase, phase, "refresh keeps spiral phase continuous");
		player.ApplyPickup(speed);
		player.ApplyPickup(rapid);
		Check(player.CurrentShotPattern == ShotMode.Spiral && player.CurrentFormMode == FormMode.Armed, "ordinary buffs do not override spiral");
		int bulletsBefore = CountBullets(world);
		controller.Tick(5);
		Check(player.CurrentShotPattern == ShotMode.Normal && !effect.Visible, "expiry restores normal behavior and visuals");
		Close(player.GetEffectiveFireInterval(), 0.18, "all expiry restores base fire interval");
		player.ApplyPickup(Config(PickupKind.Rapid, 5, 1, 0.005));
		Close(player.GetEffectiveFireInterval(), 36, "validated small positive fire multiplier is honored");
		controller.ClearBuffs();
		Check(CountBullets(world) == bulletsBefore, "expiry leaves existing bullets alive");
		player.ApplyPickup(spiral);
		Close(player.SpiralPhase, 0, "re-entering spiral resets phase");
		controller.ClearBuffs();
		player.ApplyPickup(speed);
		double pausedTime = controller.GetRemainingTime(PickupKind.Speed);
		player.SetPhysicsProcess(true);
		GetTree().Paused = true;
		await WaitSeconds(0.05);
		Close(controller.GetRemainingTime(PickupKind.Speed), pausedTime, "pause freezes buff countdown");
		GetTree().Paused = false;
		player.SetPhysicsProcess(false);
		controller.ClearBuffs();
		var pickup = AddPickup(world, speed, new Vector2(200, 100));
		Check(pickup.GetNode<Sprite2D>("Sprite2D").Texture == speed.IconTexture, "pickup uses configured icon");
		int changes = 0;
		controller.EffectsChanged += () => changes++;
		pickup.OnBodyEntered(player);
		pickup.OnBodyEntered(player);
		Check(changes == 1 && pickup.IsQueuedForDeletion(), "one pickup applies only once before deferred deletion");
		var invalid = AddPickup(world, Config(PickupKind.Speed, 0), new Vector2(200, 120));
		invalid.OnBodyEntered(player);
		Check(!invalid.IsQueuedForDeletion(), "invalid pickup is not consumed");
		invalid.QueueFree();
		var empty = AddPickup(world, null, Vector2.Zero);
		empty.OnBodyEntered(player);
		Check(!empty.IsQueuedForDeletion(), "unconfigured pickup is not consumed");
		empty.QueueFree();
		var ignored = AddPickup(world, rapid, Vector2.Zero);
		var nonPlayer = new StaticBody2D();
		ignored.OnBodyEntered(nonPlayer);
		Check(!ignored.IsQueuedForDeletion(), "non-player bodies cannot collect pickups");
		nonPlayer.Free();
		ignored.QueueFree();
		controller.ClearBuffs();
		var overlap = AddPickup(world, rapid, player.Position);
		await PhysicsFrames(4);
		await Frame();
		Check(!IsInstanceValid(overlap), "real collision collects pickup");
		Close(player.RapidFireRateMultiplier, 2, "real collision applies buff to player");
		player.Free();
		var fresh = AddPlayer(world);
		Close(fresh.BuffController.GetRemainingTime(PickupKind.Rapid), 0, "recreated player has no old timers");
		Close(fresh.GetEffectiveFireInterval(), 0.18, "recreated player has base fire interval");
		await RemoveWorld(world);
	}

	private async Task TestSpiralPattern()
	{
		var world = AddWorld(new Node2D());
		var player = AddPlayer(world);
		player.Position = new Vector2(128, 128);
		var spiral = LoadConfig("spiral");
		player.ApplyPickup(spiral);
		Close(player.GetEffectiveFireInterval(), 0.045, "spiral alone fires at quadruple normal rate");
		for (int degrees = 0; degrees < 360; degrees += 30)
		{
			int before = CountBullets(world);
			player.FireBullets(Vector2.Zero);
			Check(CountBullets(world) == before + 1, "spiral remains a single stream");
			var bullet = world.GetChild<Bullet>(-1);
			Check(bullet.Direction.IsEqualApprox(Vector2.Right.Rotated(Mathf.DegToRad(degrees))), $"spiral shot direction is {degrees} degrees");
		}
		Check(Vector2.Right.Rotated((float)player.SpiralPhase).IsEqualApprox(Vector2.Right), "twelve spiral shots complete a full rotation");
		var timer = player.ShootingTimer;
		timer.Start(0.12);
		double phase = player.SpiralPhase;
		player.ApplyPickup(spiral);
		Close(timer.TimeLeft, 0.12, "spiral refresh preserves active shooting cooldown");
		Close(player.SpiralPhase, phase, "spiral refresh preserves phase after a full rotation");
		player.ApplyPickup(LoadConfig("rapid"));
		Close(player.GetEffectiveFireInterval(), 0.0225, "rapid pickup still multiplies spiral fire rate");
		player.BuffController.Tick(5);
		Close(player.GetEffectiveFireInterval(), 0.18, "spiral expiry restores normal firing rate");
		player.ApplyPickup(spiral);
		Close(player.SpiralPhase, 0, "re-entering spiral resets phase");
		await RemoveWorld(world);
	}

	private async Task TestPickupLifetime()
	{
		var world = AddWorld(new Node2D());
		var player = AddPlayer(world);
		var speed = LoadConfig("speed");
		var pickup = AddPickup(world, speed, new Vector2(200, 200));
		pickup.SetPhysicsProcess(false);
		var sprite = pickup.GetNode<Sprite2D>("Sprite2D");
		pickup._PhysicsProcess(1.875);
		Check(sprite.Visible && !pickup.IsQueuedForDeletion(), "pickup stays visible before final second");
		pickup._PhysicsProcess(0.125);
		Check(!pickup.IsQueuedForDeletion(), "pickup remains available at two seconds");
		pickup._PhysicsProcess(0.125);
		Check(!sprite.Visible, "pickup blinks off during final second");
		pickup._PhysicsProcess(0.125);
		Check(sprite.Visible, "pickup blinks back on rapidly");
		pickup._PhysicsProcess(0.625);
		Check(!pickup.IsQueuedForDeletion(), "pickup survives until just before three seconds");
		pickup._PhysicsProcess(0.125);
		Check(pickup.IsQueuedForDeletion(), "uncollected pickup expires at three seconds");
		pickup.OnBodyEntered(player);
		var controller = player.BuffController;
		Close(controller.GetRemainingTime(PickupKind.Speed), 0, "expired pickup cannot grant a buff before deferred deletion");
		var blinking = AddPickup(world, speed, new Vector2(220, 200));
		blinking.SetPhysicsProcess(false);
		blinking._PhysicsProcess(2.125);
		Check(!blinking.GetNode<Sprite2D>("Sprite2D").Visible, "collection fixture is in hidden blink phase");
		blinking.OnBodyEntered(player);
		Close(controller.MoveSpeedMultiplier, 1.5, "hidden blink phase still allows pickup");
		Check(blinking.IsQueuedForDeletion(), "collected blinking pickup is removed");
		var natural = AddPickup(world, speed, new Vector2(240, 200));
		GetTree().Paused = true;
		await WaitSeconds(0.05);
		Check(IsInstanceValid(natural) && natural.GetNode<Sprite2D>("Sprite2D").Visible, "paused ground pickup remains visible and alive");
		GetTree().Paused = false;
		await WaitSeconds(3.15);
		Check(!IsInstanceValid(natural), "normal scene processing automatically removes uncollected pickup");
		await RemoveWorld(world);
	}

	private async Task TestProjectPhysics()
	{
		var game = AddWorld(Scene<Node2D>("game"));
		var player = game.GetNode<Player>("Player");
		player.SetPhysicsProcess(false);
		Check(CountPickups(game) == 0, "main scene starts without ground pickups");
		await PhysicsFrames(4);
		Check(CountPickups(game) == 0, "main scene does not automatically spawn pickups");
		var demos = new Godot.Collections.Array<Pickup>();
		foreach (string name in new[] { "speed", "rapid", "spiral" })
			demos.Add(AddPickup(game, LoadConfig(name), new Vector2(64 + demos.Count * 32, 64)));
		var controller = player.BuffController;
		foreach (var pickup in demos)
		{
			var type = pickup.Config.PickupType;
			player.GlobalPosition = pickup.GlobalPosition;
			await PhysicsFrames(4);
			await Frame();
			Check(!IsInstanceValid(pickup), $"demo pickup {type} can be collected on the actual map");
			Check(controller.GetRemainingTime(type) > 0, $"map pickup {type} activates correct buff");
		}
		player.ShootingTimer.Stop();
		player.SetPhysicsProcess(true);
		await PhysicsFrames(5);
		await Frame();
		Check(CountBullets(game) > 0 && player.SpiralPhase > 0, "spiral fires automatically in real physics frames");
		controller.ClearBuffs();
		player.GlobalPosition = new Vector2(24, 40);
		Input.ActionPress("move_left");
		await PhysicsFrames(24);
		Input.ActionRelease("move_left");
		Check(player.GlobalPosition.X >= 21.9 && player.GlobalPosition.X < 24, $"player collides with visible outer wall (x={player.GlobalPosition.X})");
		player.SetPhysicsProcess(false);
		var wallBullet = Scene<Bullet>("bullet");
		game.AddChild(wallBullet);
		wallBullet.Position = new Vector2(240, 40);
		wallBullet.Setup(Vector2.Right);
		Close(wallBullet.Speed, 320, "bullet scene uses default movement speed");
		Close(wallBullet.MaxLifetime, 2, "bullet scene uses default lifetime");
		await PhysicsFrames(12);
		await Frame();
		Check(!IsInstanceValid(wallBullet), "bullet is cleaned up on world collision");
		var timedBullet = Scene<Bullet>("bullet");
		timedBullet.MaxLifetime = 0.05;
		game.AddChild(timedBullet);
		timedBullet.Position = new Vector2(96, 40);
		timedBullet.Setup(Vector2.Right);
		await PhysicsFrames(8);
		await Frame();
		Check(!IsInstanceValid(timedBullet), "bullet expires without hitting a target");
		await RemoveWorld(game);
	}
}
