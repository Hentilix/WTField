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

	private static Node NewController() => GD.Load<GDScript>("res://scene/buff_controller.gd").New().As<Node>();

	private static Resource Config(int type, double duration, double movement = 1, double fire = 1)
	{
		var config = GD.Load<GDScript>("res://resources/config/pickup_config.gd").New().As<Resource>();
		config.Set("pickup_type", type);
		config.Set("duration", duration);
		config.Set("move_speed_multiplier", movement);
		config.Set("fire_rate_multiplier", fire);
		if (type == 2)
		{
			config.Set("player_form_mode", 1);
			config.Set("shot_pattern", 1);
		}
		return config;
	}

	private static double Speed(Node controller) => controller.Get("move_speed_multiplier").AsDouble();
	private static double Rapid(Node controller) => controller.Get("rapid_fire_rate_multiplier").AsDouble();
	private static double FormRate(Node controller) => controller.Get("form_fire_rate_multiplier").AsDouble();
	private static bool HasForm(Node controller, int mode) =>
		controller.Get("player_form_mode").AsInt32() == mode && controller.Get("shot_pattern").AsInt32() == mode;
	private static double Remaining(Node controller, int type) => controller.Call("get_remaining_time", type).AsDouble();
	private static bool Apply(Node target, Resource config) => target.Call("apply_pickup", config).AsBool();
	private static void Tick(Node controller, double delta) => controller.Call("tick", delta);
	private static void Clear(Node controller) => controller.Call("clear_buffs");

	private void TestController()
	{
		var controller = NewController();
		int changes = 0;
		controller.Connect("effects_changed", Callable.From(() => { changes++; }));
		var speed = Config(0, 5, 1.5);
		var rapid = Config(1, 3, 1, 2);
		var spiral = Config(2, 4, 1, 2);
		Check(Apply(controller, speed), "speed is accepted");
		Close(Speed(controller), 1.5, "speed applies immediately");
		Tick(controller, 2);
		Close(Remaining(controller, 0), 3, "time advances");
		Check(Apply(controller, speed), "repeated speed is accepted");
		Close(Remaining(controller, 0), 5, "repeat refreshes full duration");
		Close(Speed(controller), 1.5, "repeat does not stack strength");
		Check(changes == 2, "apply and refresh both notify consumers");
		Apply(controller, rapid);
		Apply(controller, spiral);
		Close(Rapid(controller) * FormRate(controller), 4, "rapid and spiral multiply");
		Check(HasForm(controller, 1), "spiral enables armed form and pattern");
		Tick(controller, 3);
		Close(Rapid(controller), 1, "rapid expires independently");
		Close(FormRate(controller), 2, "spiral survives rapid expiry");
		Close(Speed(controller), 1.5, "speed survives rapid expiry");
		Tick(controller, 1);
		Check(HasForm(controller, 0), "spiral expiry restores normal form and pattern");
		Close(Remaining(controller, 0), 1, "speed retains its own remaining time");
		Tick(controller, 1);
		Close(Speed(controller), 1, "speed expiry restores baseline");
		Close(speed.Get("duration").AsDouble(), 5, "shared config duration is never mutated");
		Close(speed.Get("move_speed_multiplier").AsDouble(), 1.5, "shared config strength is never mutated");
		for (int i = 0; i < 20; i++)
		{
			Apply(controller, speed);
			Tick(controller, 0.1);
		}
		Close(Speed(controller), 1.5, "many refreshes cannot drift strength");
		Clear(controller);
		Close(Speed(controller), 1, "clear restores speed");
		Close(Remaining(controller, 0), 0, "clear removes timers");
		Apply(controller, speed);
		speed.Set("move_speed_multiplier", 3.0);
		Apply(controller, rapid);
		Close(Speed(controller), 1.5, "active buff keeps a snapshot of shared config");
		speed.Set("move_speed_multiplier", 1.5);
		Check(!Apply(controller, Config(0, 0)), "invalid replacement is rejected");
		Close(Remaining(controller, 0), 5, "invalid replacement preserves valid buff");
		Tick(controller, -1);
		Close(Remaining(controller, 0), 5, "negative delta cannot extend timers");
		Apply(controller, Config(1, 5, 1, 2));
		Apply(controller, Config(2, 5, 1, 2));
		Tick(controller, 10);
		Close(Speed(controller), 1, "large tick expires all buffs");
		Close(Rapid(controller) * FormRate(controller), 1, "same-frame expiry resets both fire multipliers");
		Check(!Apply(controller, null), "null config is rejected");
		foreach (var invalid in new[] { Config(0, 0), Config(0, -1), Config(0, 5, 0), Config(1, 5, 1, -1), Config(0, double.NaN), Config(0, 5, double.PositiveInfinity) })
			Check(!Apply(controller, invalid), "invalid duration/multiplier is rejected");
		Close(Remaining(controller, 0), 0, "invalid configs leave no state");
		controller.Free();
		var fresh = NewController();
		Close(Speed(fresh), 1, "new controller has no old state");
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
	private static Resource LoadConfig(string name) => GD.Load<Resource>($"res://resources/config/pickup_{name}.tres");
	private static CharacterBody2D AddPlayer(Node2D world)
	{
		var player = Scene<CharacterBody2D>("player");
		world.AddChild(player);
		player.SetPhysicsProcess(false);
		return player;
	}

	private static Area2D AddPickup(Node2D world, Resource config, Vector2 position)
	{
		var pickup = Scene<Area2D>("pickup");
		pickup.Set("config", config);
		pickup.Position = position;
		world.AddChild(pickup);
		return pickup;
	}

	private static void Collect(Area2D pickup, Node body) => pickup.Call("_on_body_entered", body);
	private static double Interval(Node player) => player.Call("_get_effective_fire_interval").AsDouble();
	private static double Phase(Node player) => player.Get("spiral_phase").AsDouble();
	private static bool Fire(Node player) => player.Call("_fire_bullets", Vector2.Zero).AsBool();
	private static int CountBullets(Node world) => world.GetChildren().Count(child => child.SceneFilePath == "res://scene/bullet.tscn");
	private static int CountPickups(Node world) => world.GetChildren().Sum(child =>
		(child.SceneFilePath == "res://scene/pickup.tscn" ? 1 : 0) + CountPickups(child));

	private async Task TestIntegration()
	{
		var world = AddWorld(new Node2D());
		var player = AddPlayer(world);
		player.Position = new Vector2(100, 100);
		var controller = player.GetNode("BuffController");
		var timer = player.GetNode<Timer>("ShootingTimer");
		var effect = player.GetNode<AnimatedSprite2D>("ArmedEffectSprite");
		var body = player.GetNode<AnimatedSprite2D>("BodySprite");
		var speed = LoadConfig("speed");
		var rapid = LoadConfig("rapid");
		var spiral = LoadConfig("spiral");
		Check(new[] { speed, rapid, spiral }.All(config => config.Get("icon_texture").AsGodotObject() != null), "all configs provide icons");
		Check(Apply(player, speed), "player accepts pickup");
		await PhysicsFrames(1);
		Input.ActionPress("move_right");
		player.Call("_physics_process", 0.0);
		Input.ActionRelease("move_right");
		Close(player.Velocity.X, 180, "speed buff affects actual player movement");
		Close(player.Get("move_speed").AsDouble(), 120, "base movement remains unchanged");
		timer.Start(0.12);
		Apply(player, rapid);
		Close(timer.TimeLeft, 0.12, "pickup preserves running cooldown");
		Apply(player, spiral);
		Close(Interval(player), 0.0225, "combined buffs change actual fire interval");
		Check(effect.Visible && body.Animation == "armed_right", "spiral immediately updates visuals");
		Check(Fire(player), "spiral can fire without directional input");
		double phase = Phase(player);
		Check(phase > 0, "spiral shot advances phase");
		Apply(player, spiral);
		Close(Phase(player), phase, "refresh keeps spiral phase continuous");
		Apply(player, speed);
		Apply(player, rapid);
		Check(player.Get("current_shot_pattern").AsInt32() == 1 && player.Get("current_form_mode").AsInt32() == 1, "ordinary buffs do not override spiral");
		int bulletsBefore = CountBullets(world);
		Tick(controller, 5);
		Check(player.Get("current_shot_pattern").AsInt32() == 0 && !effect.Visible, "expiry restores normal behavior and visuals");
		Close(Interval(player), 0.18, "all expiry restores base fire interval");
		Apply(player, Config(1, 5, 1, 0.005));
		Close(Interval(player), 36, "validated small positive fire multiplier is honored");
		Clear(controller);
		Check(CountBullets(world) == bulletsBefore, "expiry leaves existing bullets alive");
		Apply(player, spiral);
		Close(Phase(player), 0, "re-entering spiral resets phase");
		Clear(controller);
		Apply(player, speed);
		double pausedTime = Remaining(controller, 0);
		player.SetPhysicsProcess(true);
		GetTree().Paused = true;
		await WaitSeconds(0.05);
		Close(Remaining(controller, 0), pausedTime, "pause freezes buff countdown");
		GetTree().Paused = false;
		player.SetPhysicsProcess(false);
		Clear(controller);
		var pickup = AddPickup(world, speed, new Vector2(200, 100));
		Check(pickup.GetNode<Sprite2D>("Sprite2D").Texture == speed.Get("icon_texture").AsGodotObject(), "pickup uses configured icon");
		int changes = 0;
		controller.Connect("effects_changed", Callable.From(() => { changes++; }));
		Collect(pickup, player);
		Collect(pickup, player);
		Check(changes == 1 && pickup.IsQueuedForDeletion(), "one pickup applies only once before deferred deletion");
		var invalid = AddPickup(world, Config(0, 0), new Vector2(200, 120));
		Collect(invalid, player);
		Check(!invalid.IsQueuedForDeletion(), "invalid pickup is not consumed");
		invalid.QueueFree();
		var empty = AddPickup(world, null, Vector2.Zero);
		Collect(empty, player);
		Check(!empty.IsQueuedForDeletion(), "unconfigured pickup is not consumed");
		empty.QueueFree();
		var ignored = AddPickup(world, rapid, Vector2.Zero);
		var nonPlayer = new StaticBody2D();
		Collect(ignored, nonPlayer);
		Check(!ignored.IsQueuedForDeletion(), "non-player bodies cannot collect pickups");
		nonPlayer.Free();
		ignored.QueueFree();
		Clear(controller);
		var overlap = AddPickup(world, rapid, player.Position);
		await PhysicsFrames(4);
		await Frame();
		Check(!IsInstanceValid(overlap), "real collision collects pickup");
		Close(Rapid(player), 2, "real collision applies buff to player");
		player.Free();
		var fresh = AddPlayer(world);
		Close(Remaining(fresh.GetNode("BuffController"), 1), 0, "recreated player has no old timers");
		Close(Interval(fresh), 0.18, "recreated player has base fire interval");
		await RemoveWorld(world);
	}

	private async Task TestSpiralPattern()
	{
		var world = AddWorld(new Node2D());
		var player = AddPlayer(world);
		player.Position = new Vector2(128, 128);
		var spiral = LoadConfig("spiral");
		Apply(player, spiral);
		Close(Interval(player), 0.045, "spiral alone fires at quadruple normal rate");
		for (int degrees = 0; degrees < 360; degrees += 30)
		{
			int before = CountBullets(world);
			Fire(player);
			Check(CountBullets(world) == before + 1, "spiral remains a single stream");
			var bullet = world.GetChild(-1);
			Check(bullet.Get("direction").AsVector2().IsEqualApprox(Vector2.Right.Rotated(Mathf.DegToRad(degrees))), $"spiral shot direction is {degrees} degrees");
		}
		Check(Vector2.Right.Rotated((float)Phase(player)).IsEqualApprox(Vector2.Right), "twelve spiral shots complete a full rotation");
		var timer = player.GetNode<Timer>("ShootingTimer");
		timer.Start(0.12);
		double phase = Phase(player);
		Apply(player, spiral);
		Close(timer.TimeLeft, 0.12, "spiral refresh preserves active shooting cooldown");
		Close(Phase(player), phase, "spiral refresh preserves phase after a full rotation");
		Apply(player, LoadConfig("rapid"));
		Close(Interval(player), 0.0225, "rapid pickup still multiplies spiral fire rate");
		Tick(player.GetNode("BuffController"), 5);
		Close(Interval(player), 0.18, "spiral expiry restores normal firing rate");
		Apply(player, spiral);
		Close(Phase(player), 0, "re-entering spiral resets phase");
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
		pickup.Call("_physics_process", 1.875);
		Check(sprite.Visible && !pickup.IsQueuedForDeletion(), "pickup stays visible before final second");
		pickup.Call("_physics_process", 0.125);
		Check(!pickup.IsQueuedForDeletion(), "pickup remains available at two seconds");
		pickup.Call("_physics_process", 0.125);
		Check(!sprite.Visible, "pickup blinks off during final second");
		pickup.Call("_physics_process", 0.125);
		Check(sprite.Visible, "pickup blinks back on rapidly");
		pickup.Call("_physics_process", 0.625);
		Check(!pickup.IsQueuedForDeletion(), "pickup survives until just before three seconds");
		pickup.Call("_physics_process", 0.125);
		Check(pickup.IsQueuedForDeletion(), "uncollected pickup expires at three seconds");
		Collect(pickup, player);
		var controller = player.GetNode("BuffController");
		Close(Remaining(controller, 0), 0, "expired pickup cannot grant a buff before deferred deletion");
		var blinking = AddPickup(world, speed, new Vector2(220, 200));
		blinking.SetPhysicsProcess(false);
		blinking.Call("_physics_process", 2.125);
		Check(!blinking.GetNode<Sprite2D>("Sprite2D").Visible, "collection fixture is in hidden blink phase");
		Collect(blinking, player);
		Close(Speed(controller), 1.5, "hidden blink phase still allows pickup");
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
		var player = game.GetNode<CharacterBody2D>("Player");
		player.SetPhysicsProcess(false);
		Check(CountPickups(game) == 0, "main scene starts without ground pickups");
		await PhysicsFrames(4);
		Check(CountPickups(game) == 0, "main scene does not automatically spawn pickups");
		var demos = new Godot.Collections.Array<Area2D>();
		foreach (string name in new[] { "speed", "rapid", "spiral" })
			demos.Add(AddPickup(game, LoadConfig(name), new Vector2(64 + demos.Count * 32, 64)));
		var controller = player.GetNode("BuffController");
		foreach (var pickup in demos)
		{
			int type = pickup.Get("config").As<Resource>().Get("pickup_type").AsInt32();
			player.GlobalPosition = pickup.GlobalPosition;
			await PhysicsFrames(4);
			await Frame();
			Check(!IsInstanceValid(pickup), $"demo pickup {type} can be collected on the actual map");
			Check(Remaining(controller, type) > 0, $"map pickup {type} activates correct buff");
		}
		player.GetNode<Timer>("ShootingTimer").Stop();
		player.SetPhysicsProcess(true);
		await PhysicsFrames(5);
		await Frame();
		Check(CountBullets(game) > 0 && Phase(player) > 0, "spiral fires automatically in real physics frames");
		Clear(controller);
		player.GlobalPosition = new Vector2(24, 40);
		Input.ActionPress("move_left");
		await PhysicsFrames(24);
		Input.ActionRelease("move_left");
		Check(player.GlobalPosition.X >= 21.9 && player.GlobalPosition.X < 24, $"player collides with visible outer wall (x={player.GlobalPosition.X})");
		player.SetPhysicsProcess(false);
		var wallBullet = Scene<Area2D>("bullet");
		game.AddChild(wallBullet);
		wallBullet.Position = new Vector2(240, 40);
		wallBullet.Call("setup", Vector2.Right);
		Close(wallBullet.Get("speed").AsDouble(), 320, "bullet scene uses default movement speed");
		Close(wallBullet.Get("max_lifetime").AsDouble(), 2, "bullet scene uses default lifetime");
		await PhysicsFrames(12);
		await Frame();
		Check(!IsInstanceValid(wallBullet), "bullet is cleaned up on world collision");
		var timedBullet = Scene<Area2D>("bullet");
		timedBullet.Set("max_lifetime", 0.05);
		game.AddChild(timedBullet);
		timedBullet.Position = new Vector2(96, 40);
		timedBullet.Call("setup", Vector2.Right);
		await PhysicsFrames(8);
		await Frame();
		Check(!IsInstanceValid(timedBullet), "bullet expires without hitting a target");
		await RemoveWorld(game);
	}
}
