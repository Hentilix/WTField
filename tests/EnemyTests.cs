using Godot;
using System;
using System.Threading.Tasks;

namespace WTField;

public partial class EnemyTests : Node
{
	private Node2D world;
	private int checks;
	private int failures;
	private const string Normal = "res://resources/config/enemy_normal.tres";
	private const string Speed = "res://resources/config/pickup_speed.tres";
	private const string Panel = "HUD/GameOver/Center/Panel/Content/";

	public override void _Ready() => Callable.From(Run).CallDeferred();

	private async void Run()
	{
		try
		{
			bool available = true;
			foreach (string path in new[] { "res://scene/enemy.tscn", "res://scene/enemy_director.gd", "res://scene/explosion.tscn" })
			{
				bool exists = FileAccess.FileExists(path);
				Check(exists, "required enemy system resource: " + path);
				available &= exists;
			}
			await TestPlayerHealth();
			if (FileAccess.FileExists("res://scene/enemy.tscn"))
				await TestEnemyVariants();
			if (available)
			{
				await TestProjectiles();
				await TestExplosions();
				await TestMapEnclosure();
				await TestNavigationAndSpawning();
				await TestDefaultSpawnLimit();
				await TestSameTickSpawns();
				await TestDeathOutcomes();
				await TestContactDamage();
				await TestSurvivalVictory();
				await TestGameRestart();
			}
		}
		catch (Exception ex)
		{
			Check(false, ex.ToString());
		}
		GD.Print($"Enemy system: {checks} checks, {failures} failures");
		GetTree().Quit(failures == 0 ? 0 : 1);
	}

	private void Check(bool condition, string message)
	{
		checks++;
		if (condition) return;
		failures++;
		GD.PrintErr("FAIL: " + message);
	}

	private void NewWorld(Node2D node = null)
	{
		world = node ?? new Node2D();
		GetTree().Root.AddChild(world);
		GetTree().CurrentScene = world;
	}

	private async Task ClearWorld()
	{
		GetTree().Paused = false;
		world.QueueFree();
		await ProcessFrame();
		GetTree().CurrentScene = null;
	}

	private SignalAwaiter ProcessFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	private SignalAwaiter PhysicsFrame() => ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
	private SignalAwaiter Delay(double seconds) => ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

	private async Task Frames(int count)
	{
		for (int i = 0; i < count; i++) await PhysicsFrame();
		await ProcessFrame();
	}

	private static T Scene<T>(string name) where T : Node =>
		GD.Load<PackedScene>($"res://scene/{name}.tscn").Instantiate<T>();

	private CharacterBody2D Enemy(Resource config, Vector2 at)
	{
		var enemy = Scene<CharacterBody2D>("enemy");
		enemy.Set("config", config);
		enemy.Position = at;
		world.AddChild(enemy);
		enemy.SetPhysicsProcess(false);
		return enemy;
	}

	private Node2D Bullet(Vector2 at)
	{
		var bullet = Scene<Node2D>("bullet");
		bullet.Position = at;
		world.AddChild(bullet);
		bullet.Call("Setup", Vector2.Right);
		bullet.SetPhysicsProcess(false);
		return bullet;
	}

	private void Wall(Vector2 at, Vector2 size)
	{
		var wall = new StaticBody2D { Position = at - world.GlobalPosition };
		wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = size } });
		world.AddChild(wall);
	}

	private static bool Damage(Node target, int amount) => target is Player p ? p.TakeDamage(amount) : target.Call("take_damage", amount).AsBool();
	private static int Hp(Node node) => node is Player p ? p.CurrentHp : node.Get("current_hp").AsInt32();
	private static bool Dead(Node node) => node is Player p ? p.IsDead : node.Get("is_dead").AsBool();
	private static void Tick(Node node, double delta) => node._PhysicsProcess(delta);
	private static bool Approx(double value, double expected) => Mathf.IsEqualApprox((float)value, (float)expected);

	private async Task TestPlayerHealth()
	{
		NewWorld();
		var player = Scene<CharacterBody2D>("player");
		world.AddChild(player);
		player.SetPhysicsProcess(false);
		Check(player.HasMethod(Player.MethodName.TakeDamage), "player accepts combat damage");
		if (!player.HasMethod(Player.MethodName.TakeDamage))
		{
			await ClearWorld();
			return;
		}
		int changes = 0, deaths = 0;
		player.Connect(Player.SignalName.HealthChanged, Callable.From<long, long>((_, _) => changes++));
		player.Connect(Player.SignalName.Died, Callable.From(() => { deaths++; }));
		Check(Hp(player) == 3, "player begins with three health");
		Check(!Damage(player, 0), "zero damage is rejected");
		Check(Damage(player, 1), "first damage is accepted");
		Check(Hp(player) == 2, "contact removes one health");
		Check(!Damage(player, 1), "simultaneous damage respects invulnerability");
		Tick(player, 0.5);
		Check(!Damage(player, 1), "invulnerability lasts a full second");
		Tick(player, 0.5);
		Check(Damage(player, 1), "damage is accepted after one second");
		Tick(player, 1);
		Check(Damage(player, 1) && Dead(player), "third hit kills player");
		Check(!Damage(player, 1), "dead player rejects further damage");
		Check(!player.Call(Player.MethodName.ApplyPickup, GD.Load(Speed)).AsBool(), "dead player cannot collect buffs");
		Check(!player.Call(Player.MethodName.FireBullets, Vector2.Right).AsBool(), "dead player cannot fire");
		Check(changes == 3 && deaths == 1, "health changes and death notify exactly once");
		await ClearWorld();
	}

	private async Task TestEnemyVariants()
	{
		NewWorld();
		var variants = new (string Name, int Hp, float Speed, int Row, float Drop, Vector3 Weights)[]
		{
			("normal", 4, 40, 1, 0.2f, new(0.5f, 0.5f, 0)),
			("armored", 8, 30, 3, 0.2f, new(0.4f, 0.4f, 0.2f)),
			("fast", 2, 60, 2, 0.2f, new(0.4f, 0.4f, 0.2f)),
			("explosive", 4, 40, 0, 0.8f, new(0.2f, 0.2f, 0.6f))
		};
		foreach (var v in variants)
		{
			var config = GD.Load<Resource>($"res://resources/config/enemy_{v.Name}.tres");
			Check(config != null, "variant config exists: " + v.Name);
			if (config == null) continue;
			Check(config.Get("max_hp").AsInt32() == v.Hp && Approx(config.Get("move_speed").AsDouble(), v.Speed), "variant health and speed: " + v.Name);
			Check(Approx(config.Get("drop_chance").AsDouble(), v.Drop) && config.Get("drop_weights").AsVector3().IsEqualApprox(v.Weights), "variant drop rate and conditional weights: " + v.Name);
			int PickupType(double roll) => config.Call("choose_pickup", roll).AsGodotObject().Get(PickupConfig.PropertyName.PickupType).AsInt32();
			Check(PickupType(0) == 0, "drop range starts with speed");
			Check(PickupType(v.Weights.X) == 1, "drop boundary advances to rapid");
			Check(PickupType(0.99999) == (v.Name == "normal" ? 1 : 2), "drop range ends with allowed pickup");
			var enemy = Enemy(config, new(100, 100));
			var sprite = enemy.GetNode<AnimatedSprite2D>("BodySprite");
			var frame = (AtlasTexture)sprite.SpriteFrames.GetFrameTexture("move", 0);
			Check(frame.Region == new Rect2(0, v.Row * 32, 32, 32), "variant selects correct sprite row: " + v.Name);
			Check(sprite.SpriteFrames.GetFrameCount("death") == 6, "six death frames");
			var circle = (CircleShape2D)enemy.GetNode<CollisionShape2D>("CollisionShape2D").Shape;
			Check(Approx(circle.Radius, v.Name == "fast" ? 4 : 6), "variant collision radius");
			int deaths = 0;
			enemy.Connect("died", Callable.From<Node2D>(_ => deaths++));
			Check(!Damage(enemy, -1), "negative enemy damage is rejected");
			for (int hit = 1; hit < v.Hp; hit++)
				Check(Damage(enemy, 1) && !Dead(enemy), "enemy survives nonlethal bullet");
			Check(Damage(enemy, 1) && Dead(enemy), "exact bullet count kills variant");
			Check(!Damage(enemy, 1) && deaths == 1, "enemy death cannot repeat");
			Check(sprite.Animation == "death" && enemy.Velocity == Vector2.Zero, "death starts effect and stops movement");
		}
		await Delay(0.8);
		Check(world.GetChildCount() == 0, "completed death animations clean up enemies");
		await ClearWorld();
	}

	private async Task TestProjectiles()
	{
		NewWorld();
		var config = GD.Load(Normal);
		var first = Enemy(config, new(50, 50));
		var second = Enemy(config, new(80, 50));
		Wall(new(110, 50), new(2, 60));
		await Frames(3);
		var bullet = Bullet(new(10, 50));
		Tick(bullet, 0.5);
		Check(Hp(first) == 3 && Hp(second) == 4, "fast bullet hits only nearest enemy before wall");
		Tick(bullet, 0.5);
		Check(Hp(first) == 3, "consumed bullet cannot damage twice");
		await ProcessFrame();
		Check(!IsInstanceValid(bullet), "enemy hit consumes bullet");
		var hidden = Enemy(config, new(140, 50));
		await Frames(2);
		var wallBullet = Bullet(new(95, 50));
		Tick(wallBullet, 0.5);
		Check(Hp(hidden) == 4 && wallBullet.IsQueuedForDeletion(), "wall blocks enemy hit behind it");
		var overlap = Bullet(second.GlobalPosition);
		Tick(overlap, 0);
		Check(Hp(second) == 3 && overlap.IsQueuedForDeletion(), "bullet born overlapping enemy hits once");
		var graze = Bullet(new(10, 58));
		Tick(graze, 0.2);
		Check(Hp(first) == 2, "swept bullet radius catches a grazing hit");
		await ClearWorld();
	}

	private async Task TestExplosions()
	{
		NewWorld();
		var normal = GD.Load(Normal);
		var near = Enemy(normal, new(80, 100));
		var edge = Enemy(normal, new(100, 132));
		var outside = Enemy(normal, new(100, 133));
		var blocked = Enemy(normal, new(124, 100));
		Wall(new(112, 100), new(2, 20));
		var player = Scene<CharacterBody2D>("player");
		player.Position = new(90, 90);
		world.AddChild(player);
		player.SetPhysicsProcess(false);
		await Frames(3);
		var explosion = Scene<Node2D>("explosion");
		explosion.Position = new(100, 100);
		world.AddChild(explosion);
		explosion.Call("detonate");
		explosion.Call("detonate");
		Check(Dead(near) && Dead(edge), "explosion kills normal enemies through inclusive radius 32");
		Check(Hp(outside) == 4, "explosion respects center-distance boundary");
		Check(Hp(blocked) == 4, "World wall blocks explosion");
		Check(Hp(player) == 2, "explosion deals one player damage once");
		Check(!Damage(player, 1), "explosion and contact share player invulnerability");
		await Delay(0.8);
		Check(!IsInstanceValid(explosion), "explosion animation cleans itself up");
		await ClearWorld();
	}

	private (Node Director, CharacterBody2D Player) StartGame(Vector2 shift = default)
	{
		var game = Scene<Node2D>("game");
		game.Position = shift;
		NewWorld(game);
		var director = game.GetNode<Node>("EnemyDirector");
		var player = game.GetNode<CharacterBody2D>("Player");
		director.SetPhysicsProcess(false);
		player.SetPhysicsProcess(false);
		return (director, player);
	}

	private async Task TestMapEnclosure()
	{
		var (director, player) = StartGame();
		await Frames(4);
		var ground = world.GetNode<TileMapLayer>("GroundTileMapLayer");
		var doors = world.GetNode<TileMapLayer>("OverlayTileMapLayer");
		Check(ground.Position == Vector2.Zero && ground.GetUsedRect() == new Rect2I(0, 0, 16, 16), "map uses aligned 16 by 16 grid");
		Check(doors.GetUsedCells().Count == 2, "map contains exactly two decorative red doors");
		foreach (Vector2I cell in new Vector2I[] { new(0, 7), new(15, 7) })
		{
			var tile = doors.GetCellTileData(cell);
			var center = doors.MapToLocal(cell) - (Vector2)tile.TextureOrigin;
			Check(Approx(center.Y, 128), "tall door artwork is centered on the boundary midpoint");
		}
		var space = world.GetWorld2D().DirectSpaceState;
		for (int y = 0; y < 16; y++)
		{
			for (int x = 0; x < 16; x++)
			{
				if (x != 0 && x != 15 && y != 0 && y != 15) continue;
				var query = new PhysicsPointQueryParameters2D { Position = new(x * 16 + 8, y * 16 + 8), CollisionMask = 1 };
				Check(space.IntersectPoint(query).Count > 0, $"outer wall has World collision at cell {new Vector2I(x, y)}");
			}
		}
		foreach (Vector2 point in new Vector2[] { new(24, 120), new(40, 120), new(24, 136), new(40, 136), new(232, 120), new(216, 120), new(232, 136), new(216, 136) })
			Check(director.Call("is_position_clear", point).AsBool() && director.Call("has_route", point, player.Position).AsBool(), $"red-gate inward corridor is clear and reachable at {point}");
		var enemy = Enemy(GD.Load(Normal), new(64, 64));
		var samples = new (Vector2 Start, Vector2 Direction)[]
		{
			(new(32, 128), Vector2.Left), (new(224, 128), Vector2.Right),
			(new(128, 32), Vector2.Up), (new(128, 224), Vector2.Down),
			(new(32, 32), new(-1, -1)), (new(224, 32), new(1, -1)),
			(new(32, 224), new(-1, 1)), (new(224, 224), new(1, 1))
		};
		static bool Inside(Vector2 p) => p.X >= 21.9 && p.X <= 234.1 && p.Y >= 21.9 && p.Y <= 234.1;
		foreach (var (start, direction) in samples)
		{
			player.Position = start;
			player.MoveAndCollide(direction * 64);
			Check(Inside(player.Position), $"player cannot cross wall, gate or corner from {start}");
			enemy.Position = start;
			enemy.MoveAndCollide(direction * 64);
			Check(Inside(enemy.Position), $"enemy cannot cross wall, gate or corner from {start}");
			var bullet = Bullet(start);
			bullet.Call("Setup", direction);
			Tick(bullet, 0.3);
			Check(bullet.IsQueuedForDeletion(), $"bullet stops at wall, gate or corner from {start}");
		}
		await ClearWorld();
	}

	private static int Alive(Node director) => director.Call("get_alive_count").AsInt32();
	private static void Advance(Node director, double delta) => director.Call("advance_spawning", delta);
	private static CharacterBody2D Spawn(Node director, Resource config, Vector2 point) =>
		(CharacterBody2D)director.Call("spawn_enemy", config, point).AsGodotObject();

	private Godot.Collections.Array<Node> Enemies() => GetTree().GetNodesInGroup("enemies");

	private async Task TestNavigationAndSpawning()
	{
		var (director, player) = StartGame();
		Check(world.HasNode("EnemyDirector"), "main scene contains enemy director");
		await Frames(4);
		Check(director.Get("navigation_ready").AsBool(), "navigation initializes after physics synchronization");
		var points = (Node)director.Get("spawn_points").AsGodotObject();
		Check(points.GetChildCount() == 2, "main map has two red-gate spawns");
		var gate = points.GetNode<Marker2D>("LeftGate");
		var secondGate = points.GetNodeOrNull<Marker2D>("RightGate");
		Check(gate.Position == new Vector2(8, 128), "left gate is at boundary midpoint");
		Check(secondGate != null && secondGate.Position == new Vector2(248, 128), "right gate is at boundary midpoint");
		if (secondGate == null)
			secondGate = new Marker2D { Name = "RightGate", Position = new(248, 128), Rotation = Mathf.Pi };
		else
			points.RemoveChild(secondGate);
		Check(director.Get("alive_limit").AsInt32() == 15, "default shared alive limit is fifteen");
		var configs = director.Get("enemy_configs").AsGodotArray();
		foreach (var (roll, index) in new (double, int)[] { (0, 0), (0.59999, 0), (0.6, 1), (0.74999, 1), (0.75, 2), (0.89999, 2), (0.9, 3), (0.99999, 3) })
			Check(director.Call("choose_enemy", roll).AsGodotObject() == configs[index].AsGodotObject(), $"spawn probability boundary {roll}");
		Advance(director, 1.99);
		Check(Alive(director) == 0, "initial two-second delay prevents early spawn");
		Advance(director, 0.01);
		Check(Alive(director) == 1, "one red gate spawns one enemy after initial delay");
		foreach (Node2D enemy in Enemies())
		{
			enemy.SetPhysicsProcess(false);
			Check(enemy.GlobalPosition.DistanceTo(player.GlobalPosition) >= 64, "gate spawn respects player safety distance");
			Check(enemy.GlobalPosition.X > gate.GlobalPosition.X && enemy.GlobalPosition.X <= gate.GlobalPosition.X + 32, "enemy spawns inward within own gate region");
			enemy.Position = new(150, 150);
		}
		points.AddChild(secondGate);
		Advance(director, 1.49);
		Check(Alive(director) == 1, "per-gate interval is a full 1.5 seconds");
		Advance(director, 0.01);
		Check(Alive(director) == 3, "two gates each spawn one enemy in a tick");
		foreach (Node2D enemy in Enemies())
		{
			enemy.SetPhysicsProcess(false);
			enemy.Position = new(150, 150);
		}
		await Frames(2);
		director.Set("alive_limit", 4);
		Advance(director, 1.5);
		Check(Alive(director) == 4, "shared cap applies across gates");
		var capSpawn = (Node2D)Enemies()[^1];
		Check(capSpawn.GlobalPosition.X >= 216, "rotating gate order gives right gate the next available slot");
		capSpawn.Free();
		await Frames(2);
		Advance(director, 1.5);
		capSpawn = (Node2D)Enemies()[^1];
		Check(capSpawn.GlobalPosition.X <= 40, "next free slot rotates back to left gate");
		Advance(director, 20);
		Check(Alive(director) == 4, "blocked intervals do not accumulate a burst");
		foreach (var enemy in Enemies()) enemy.Free();
		await Frames(2);
		secondGate.QueueFree();
		await ProcessFrame();
		player.Position = new(30, 128);
		Advance(director, 1.5);
		Check(Alive(director) == 0, "player camping a gate suppresses unsafe spawning");
		player.Position = new(180, 180);
		Wall(new(24, 128), new(64, 48));
		await Frames(3);
		Advance(director, 1.5);
		Check(Alive(director) == 0, "live World obstruction blocks gate spawn");
		await ClearWorld();
		await TestPathProgress(Vector2.Zero);
		await TestPathProgress(new(37, 19));
	}

	private async Task TestPathProgress(Vector2 shift)
	{
		var (director, player) = StartGame(shift);
		player.Position = new(184, 104);
		Wall(shift + new Vector2(128, 104), new(16, 112));
		await Frames(3);
		director.Call("rebuild_navigation");
		var enemy = Spawn(director, GD.Load(Normal), shift + new Vector2(72, 104));
		float start = enemy.GlobalPosition.DistanceTo(player.GlobalPosition);
		for (int frame = 0; frame < 330; frame++) await PhysicsFrame();
		Check(enemy.GlobalPosition.DistanceTo(player.GlobalPosition) < 20, $"enemy repeatedly repaths around wall and reaches player with map shift {shift} (start {start}, end {enemy.GlobalPosition})");
		Check(!enemy.TestMove(enemy.GlobalTransform, Vector2.Zero), "enemy never embeds in World geometry");
		await ClearWorld();
	}

	private async Task TestDefaultSpawnLimit()
	{
		var (director, _) = StartGame();
		await Frames(4);
		var config = GD.Load(Normal).Duplicate();
		config.Set("drop_chance", 0.0);
		for (int i = 0; i < 14; i++)
			Spawn(director, config, new(150, 150)).SetPhysicsProcess(false);
		Advance(director, 2);
		Check(Alive(director) == 15, "two gates share the last slot when fourteen enemies are alive");
		foreach (Node2D enemy in Enemies())
		{
			enemy.SetPhysicsProcess(false);
			enemy.Position = new(150, 150);
		}
		await Frames(2);
		Advance(director, 1.5);
		Check(Alive(director) == 15, "default shared cap prevents a sixteenth living enemy");
		var victim = Enemies()[0];
		Check(Damage(victim, Hp(victim)) && Alive(director) == 14, "enemy death immediately releases one shared slot");
		Advance(director, 1.49);
		Check(Alive(director) == 14, "released slot waits for the next complete 1.5-second interval");
		Advance(director, 0.01);
		Check(Alive(director) == 15, "next interval refills only the released slot");
		await ClearWorld();
	}

	private async Task TestSameTickSpawns()
	{
		var (director, player) = StartGame();
		player.Position = new(180, 180);
		await Frames(4);
		var points = (Node)director.Get("spawn_points").AsGodotObject();
		for (int i = 0; i < 2; i++) points.AddChild(points.GetChild(0).Duplicate());
		((RandomNumberGenerator)director.Get("rng").AsGodotObject()).Seed = 7;
		director.Call("spawn_cycle");
		var enemies = Enemies();
		bool separated = true;
		static double Radius(Node e) => e.Get("config").AsGodotObject().Get("collision_radius").AsDouble();
		for (int i = 0; i < enemies.Count; i++)
		{
			for (int j = i + 1; j < enemies.Count; j++)
			{
				var first = (Node2D)enemies[i];
				var second = (Node2D)enemies[j];
				separated &= first.GlobalPosition.DistanceTo(second.GlobalPosition) >= Radius(first) + Radius(second);
			}
		}
		Check(separated, "same-tick gate spawns never overlap unregistered enemy bodies");
		await ClearWorld();
	}

	private static int CountType(Node parent, string type)
	{
		int count = 0;
		foreach (var child in parent.GetChildren())
		{
			if (child.GetType().Name == type || (child.GetScript().AsGodotObject() is Script script && script.GetGlobalName() == type)) count++;
			count += CountType(child, type);
		}
		return count;
	}

	private async Task TestDeathOutcomes()
	{
		var (director, player) = StartGame();
		player.Position = new(200, 200);
		await Frames(4);
		var guaranteed = GD.Load(Normal).Duplicate();
		guaranteed.Set("drop_chance", 1.0);
		var victim = Spawn(director, guaranteed, new(80, 80));
		Damage(victim, 100);
		Damage(victim, 100);
		Check(Alive(director) == 0, "death immediately releases living capacity");
		await ProcessFrame();
		Check(CountType(world, "Pickup") == 1, "one death drops at most one pickup");
		var explosive = GD.Load("res://resources/config/enemy_explosive.tres").Duplicate();
		explosive.Set("drop_chance", 0.0);
		var a = Spawn(director, explosive, new(80, 100));
		var b = Spawn(director, explosive, new(104, 100));
		var c = Spawn(director, explosive, new(128, 100));
		foreach (var enemy in new[] { a, b, c }) enemy.SetPhysicsProcess(false);
		Damage(a, 4);
		a.Position = new(230, 230);
		await ProcessFrame();
		Check(Dead(a) && Dead(b) && Dead(c), "saved death origin allows one-shot explosion chain");
		Check(CountType(world, "Explosion") == 3, "chain creates exactly one effect per explosive enemy");
		await ClearWorld();
	}

	private async Task TestContactDamage()
	{
		foreach (string variant in new[] { "normal", "armored", "fast", "explosive" })
		{
			NewWorld();
			var player = Scene<CharacterBody2D>("player");
			player.Position = new(100, 100);
			world.AddChild(player);
			var enemy = Enemy(GD.Load($"res://resources/config/enemy_{variant}.tres"), player.Position);
			enemy.Set("target", player);
			enemy.SetPhysicsProcess(true);
			await Frames(5);
			Check(Hp(player) == 2, $"{variant} real overlap deals exactly one initial damage");
			await Delay(1.1);
			Check(Hp(player) == 1, $"{variant} continuous overlap damages again after invulnerability");
			await ClearWorld();
		}
	}

	private async Task TestSurvivalVictory()
	{
		var (director, player) = StartGame();
		var game = world;
		game.SetPhysicsProcess(false);
		var countdown = game.GetNodeOrNull<TextureProgressBar>("HUD/Countdown");
		Check(countdown != null, "survival countdown is visible in the HUD");
		Check(game.HasMethod(Node.MethodName._PhysicsProcess), "game advances the survival countdown");
		if (countdown == null || !game.HasMethod(Node.MethodName._PhysicsProcess))
		{
			await ClearWorld();
			return;
		}
		await Frames(4);
		Check(countdown.Visible && Approx(countdown.Value, 60) && Approx(countdown.Ratio, 1), "round begins with a full sixty-second bar");
		var texture = countdown.TextureProgress as AtlasTexture;
		Check(texture != null && texture.Atlas == GD.Load("res://resources/texture/道具ui.png") && texture.Region == new Rect2(16, 6, 48, 7), "countdown uses the top green bar from the item UI atlas");
		Tick(game, 30);
		Check(Approx(countdown.Value, 30) && Approx(countdown.Ratio, 0.5), "thirty elapsed seconds leave half of the green bar");
		GetTree().Paused = true;
		Tick(game, 10);
		Check(Approx(countdown.Value, 30), "paused gameplay does not consume survival time");
		GetTree().Paused = false;
		Tick(game, 29.75);
		var gameOver = game.GetNode<Control>("HUD/GameOver");
		Check(!GetTree().Paused && !gameOver.Visible && Approx(countdown.Value, 0.25), "survival cannot win before the full minute");
		Damage(player, 2);
		player.Call(Player.MethodName.ApplyPickup, GD.Load(Speed));
		var enemy = Spawn(director, GD.Load(Normal), new(150, 150));
		player.Call(Player.MethodName.FireBullets, Vector2.Right);
		Tick(game, 0.25);
		var title = game.GetNode<Label>(Panel + "Title");
		Check(Hp(player) == 1 && !Dead(player) && GetTree().Paused, "surviving sixty seconds with one health ends the round");
		Check(countdown.Value == 0 && gameOver.Visible && title.Text.Contains("胜利"), "timeout empties the bar and displays victory");
		var beforePosition = enemy.Position;
		var buffs = player.Get(Player.PropertyName.BuffController).AsGodotObject();
		double beforeBuff = buffs.Call(BuffController.MethodName.GetRemainingTime, 0).AsDouble();
		int beforeCount = Alive(director);
		player.SetPhysicsProcess(true);
		director.SetPhysicsProcess(true);
		game.SetPhysicsProcess(true);
		await Delay(0.1);
		Check(enemy.Position == beforePosition && Alive(director) == beforeCount && buffs.Call(BuffController.MethodName.GetRemainingTime, 0).AsDouble() == beforeBuff, "victory freezes combat, spawning and buff time");
		Tick(game, 5);
		((Game)game).EndGame(false);
		Check(countdown.Value == 0 && title.Text.Contains("胜利"), "finished victory cannot count down again or change to defeat");
		await PressRestart(game);
		countdown = world.GetNode<TextureProgressBar>("HUD/Countdown");
		Check(!GetTree().Paused && world != game && !world.GetNode<Control>("HUD/GameOver").Visible, "restart after victory begins a new active round");
		Check(countdown.Value > 59 && countdown.Value <= 60 && Hp(world.GetNode("Player")) == 3, "restart restores full survival time and health");
		Check(Enemies().Count == 0 && CountType(world, "Bullet") == 0, "victory restart clears the finished round's enemies and bullets");
		double beforeTime = countdown.Value;
		await Frames(4);
		Check(countdown.Value < beforeTime, "new round countdown advances automatically during gameplay");
		await ClearWorld();
	}

	private async Task PressRestart(Node game)
	{
		game.GetNode<Button>(Panel + "Restart").EmitSignal(BaseButton.SignalName.Pressed);
		await ProcessFrame();
		await ProcessFrame();
		world = (Node2D)GetTree().CurrentScene;
	}

	private async Task TestGameRestart()
	{
		var (director, player) = StartGame();
		var game = world;
		Check(game.HasMethod(Game.MethodName.RestartGame), "main scene supports game-over restart");
		if (!game.HasMethod(Game.MethodName.RestartGame))
		{
			await ClearWorld();
			return;
		}
		game.SetPhysicsProcess(false);
		await Frames(4);
		if (game.HasMethod(Node.MethodName._PhysicsProcess)) Tick(game, 59.75);
		player.Call(Player.MethodName.ApplyPickup, GD.Load(Speed));
		Spawn(director, GD.Load(Normal), new(150, 150));
		player.Call(Player.MethodName.FireBullets, Vector2.Right);
		Damage(player, 1);
		var count = game.GetNodeOrNull<Label>("HUD/Health/Count");
		var avatar = game.GetNodeOrNull<TextureRect>("HUD/Health/Avatar");
		Check(count != null && count.Text == "× 2", "avatar counter reflects player health signal");
		Check(avatar != null && avatar.Texture == GD.Load("res://resources/texture/icon.png") && avatar.Size == new Vector2(32, 32), "life HUD uses a 32 by 32 character avatar");
		Check(avatar != null && avatar.TextureFilter == CanvasItem.TextureFilterEnum.Nearest, "life avatar keeps pixel-art filtering");
		Tick(player, 1);
		Damage(player, 1);
		Tick(player, 1);
		Damage(player, 1);
		Check(GetTree().Paused && game.GetNode<Control>("HUD/GameOver").Visible, "player death pauses world and shows game over");
		if (game.HasMethod(Node.MethodName._PhysicsProcess))
		{
			Tick(game, 1);
			Check(game.GetNode<Label>(Panel + "Title").Text == "游戏结束", "death immediately before the deadline cannot become victory");
			Check(Approx(game.GetNode<TextureProgressBar>("HUD/Countdown").Value, 0.25), "defeat stops the remaining countdown");
		}
		Check(count != null && count.Text == "× 0", "dead player's avatar counter shows zero");
		Check(game.GetNode("HUD").ProcessMode == ProcessModeEnum.Always, "game-over interface remains active while paused");
		int before = Alive(director);
		Advance(director, 10);
		Check(Alive(director) == before, "dead player stops red-gate spawning");
		await PressRestart(game);
		Check(!GetTree().Paused && world != game, "restart button unpauses and replaces entire scene");
		player = world.GetNode<CharacterBody2D>("Player");
		Check(Hp(player) == 3 && !Dead(player) && player.Get(Player.PropertyName.InvulnerabilityRemaining).AsDouble() == 0, "restart resets all player damage state");
		count = world.GetNodeOrNull<Label>("HUD/Health/Count");
		Check(count != null && count.Text == "× 3", "restart restores avatar counter to three");
		Check(player.Get(Player.PropertyName.BuffController).AsGodotObject().Get(BuffController.PropertyName.MoveSpeedMultiplier).AsDouble() == 1, "restart clears old buffs");
		Check(Enemies().Count == 0 && CountType(world, "Bullet") == 0 && CountType(world, "Pickup") == 0 && CountType(world, "Explosion") == 0, "restart clears enemies, bullets, drops and effects");
		await Frames(4);
		director = world.GetNode("EnemyDirector");
		director.SetPhysicsProcess(false);
		Advance(director, 1.8);
		Check(Alive(director) == 0, "restart restores initial spawn delay");
		await ClearWorld();
	}
}
