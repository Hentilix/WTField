using Godot;
using Godot.Collections;
using System;
using System.Collections.Generic;

namespace WTField;

[GlobalClass]
public partial class EnemyDirector : Node2D
{
	private const float NavigationRadius = 6;
	[Export] public Array<EnemyConfig> EnemyConfigs { get; set; }
	[Export] public double InitialDelay { get; set; } = 2;
	[Export] public double SpawnInterval { get; set; } = 1.5;
	[Export] public int AliveLimit { get; set; } = 15;
	[Export] public float MinimumPlayerDistance { get; set; } = 64;
	[Export] public float GateDepth { get; set; } = 32;

	public Node2D SpawnPoints { get; private set; }
	public bool NavigationReady { get; private set; }
	public RandomNumberGenerator Rng { get; } = new();
	public int GetAliveCount() => _living.Count;
	private readonly AStarGrid2D _navigation = new();
	private readonly List<Enemy> _living = new();
	private readonly Queue<(Vector2 Position, EnemyConfig Config)> _pendingDeaths = new();
	private PackedScene _enemyScene;
	private PackedScene _pickupScene;
	private PackedScene _explosionScene;
	private bool _resolvingDeaths;
	private double _remaining;
	private int _nextGate;
	private Player _player;
	private TileMapLayer _ground;

	public override void _Ready()
	{
		EnemyConfigs ??= new Array<EnemyConfig>()
		{
			GD.Load<EnemyConfig>("res://resources/config/enemy_normal.tres"),
			GD.Load<EnemyConfig>("res://resources/config/enemy_armored.tres"),
			GD.Load<EnemyConfig>("res://resources/config/enemy_fast.tres"),
			GD.Load<EnemyConfig>("res://resources/config/enemy_explosive.tres")
		};
		_enemyScene = GD.Load<PackedScene>("res://scene/enemy.tscn");
		_pickupScene = GD.Load<PackedScene>("res://scene/pickup.tscn");
		_explosionScene = GD.Load<PackedScene>("res://scene/explosion.tscn");
		_player = GetParent().GetNode<Player>("Player");
		_ground = GetParent().GetNode<TileMapLayer>("GroundTileMapLayer");
		SpawnPoints = GetNode<Node2D>("SpawnPoints");
		Rng.Randomize();
		_remaining = InitialDelay;
		Callable.From(InitializeNavigation).CallDeferred();
	}

	private async void InitializeNavigation()
	{
		var tree = GetTree();
		await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
		await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
		if (IsInstanceValid(this) && IsInsideTree()) RebuildNavigation();
	}

	private IEnumerable<Vector2I> Cells()
	{
		var region = _navigation.Region;
		for (int y = region.Position.Y; y < region.End.Y; y++)
			for (int x = region.Position.X; x < region.End.X; x++)
				yield return new Vector2I(x, y);
	}

	public void RebuildNavigation()
	{
		_navigation.Region = _ground.GetUsedRect();
		_navigation.CellSize = _ground.TileSet.TileSize;
		_navigation.Offset = _ground.ToGlobal(_ground.MapToLocal(Vector2I.Zero));
		_navigation.DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles;
		_navigation.DefaultComputeHeuristic = AStarGrid2D.Heuristic.Octile;
		_navigation.DefaultEstimateHeuristic = AStarGrid2D.Heuristic.Octile;
		_navigation.Update();
		foreach (var cell in Cells())
			_navigation.SetPointSolid(cell, _ground.GetCellSourceId(cell) == -1 || !IsPositionClear(_navigation.GetPointPosition(cell)));
		NavigationReady = true;
	}

	public override void _PhysicsProcess(double delta) => AdvanceSpawning(delta);

	public void AdvanceSpawning(double delta)
	{
		if (!NavigationReady || _player.IsDead) return;
		_remaining -= delta;
		if (_remaining > 0.000001) return;
		_remaining = SpawnInterval;
		SpawnCycle();
	}

	public void SpawnCycle()
	{
		if (!NavigationReady || _player.IsDead) return;
		int gates = SpawnPoints.GetChildCount();
		if (gates == 0) return;
		for (int i = 0; i < gates && GetAliveCount() < AliveLimit; i++)
		{
			var gate = SpawnPoints.GetChild<Node2D>((_nextGate + i) % gates);
			var candidates = GateCandidates(gate);
			if (candidates.Count == 0) continue;
			var point = candidates[Rng.RandiRange(0, candidates.Count - 1)];
			SpawnEnemy(ChooseEnemy(Rng.Randf()), point);
		}
		_nextGate = (_nextGate + 1) % gates;
	}

	public EnemyConfig ChooseEnemy(double roll)
	{
		double total = 0;
		foreach (var config in EnemyConfigs) total += config.SpawnWeight;
		double point = Math.Clamp(roll, 0, 0.999999) * total;
		foreach (var config in EnemyConfigs)
		{
			point -= config.SpawnWeight;
			if (point < -0.0000001) return config;
		}
		return EnemyConfigs[^1];
	}

	public Enemy SpawnEnemy(EnemyConfig config, Vector2 at)
	{
		var enemy = _enemyScene.Instantiate<Enemy>();
		enemy.Config = config;
		enemy.Target = _player;
		enemy.Director = this;
		enemy.Position = GetParent<Node2D>().ToLocal(at);
		enemy.Died += OnEnemyDied;
		enemy.TreeExiting += () => _living.Remove(enemy);
		_living.Add(enemy);
		GetParent().AddChild(enemy);
		return enemy;
	}

	private List<Vector2> GateCandidates(Node2D gate)
	{
		var candidates = new List<Vector2>();
		var inward = gate.GlobalTransform.X.Normalized();
		foreach (var cell in Cells())
		{
			if (_navigation.IsPointSolid(cell)) continue;
			var point = _navigation.GetPointPosition(cell);
			var offset = point - gate.GlobalPosition;
			float depth = offset.Dot(inward);
			if (depth <= 0 || depth > GateDepth || Mathf.Abs(offset.Dot(inward.Orthogonal())) > 8) continue;
			if (point.DistanceSquaredTo(_player.GlobalPosition) < MinimumPlayerDistance * MinimumPlayerDistance) continue;
			// 同帧生成的敌人可能尚未注册到物理空间。
			bool occupied = _living.Exists(enemy =>
			{
				float clearance = NavigationRadius + enemy.Config.CollisionRadius;
				return point.DistanceSquaredTo(enemy.GlobalPosition) < clearance * clearance;
			});
			if (!occupied && IsPositionClear(point, 1 | 4) && HasRoute(point, _player.GlobalPosition))
				candidates.Add(point);
		}
		return candidates;
	}

	private static PhysicsShapeQueryParameters2D CircleQuery(Vector2 at, float radius, uint mask = 1) => new()
	{
		Shape = new CircleShape2D { Radius = radius },
		Transform = new Transform2D(0, at),
		CollisionMask = mask,
		CollideWithAreas = false
	};

	public bool IsPositionClear(Vector2 at, uint mask = 1) =>
		GetWorld2D().DirectSpaceState.IntersectShape(CircleQuery(at, NavigationRadius, mask)).Count == 0;

	private bool SegmentClear(Vector2 from, Vector2 to, float radius)
	{
		var query = CircleQuery(from, radius);
		var space = GetWorld2D().DirectSpaceState;
		if (space.IntersectShape(query).Count > 0) return false;
		query.Motion = to - from;
		return space.CastMotion(query)[0] >= 1;
	}

	private Vector2I? NearestCell(Vector2 at)
	{
		Vector2I? closest = null;
		float distance = float.PositiveInfinity;
		foreach (var cell in Cells())
		{
			if (_navigation.IsPointSolid(cell)) continue;
			float squared = _navigation.GetPointPosition(cell).DistanceSquaredTo(at);
			if (squared >= distance) continue;
			distance = squared;
			closest = cell;
		}
		return closest;
	}

	public bool HasRoute(Vector2 from, Vector2 to) =>
		NearestCell(from) is Vector2I start && NearestCell(to) is Vector2I end && _navigation.GetIdPath(start, end).Count > 0;

	public Vector2 GetMovementDirection(Enemy enemy, double delta)
	{
		var from = enemy.GlobalPosition;
		var to = _player.GlobalPosition;
		float radius = enemy.Config.CollisionRadius;
		if (from.DistanceSquaredTo(to) < 1) return Vector2.Zero;
		if (SegmentClear(from, to, radius))
		{
			enemy.Waypoints.Clear();
			return from.DirectionTo(to);
		}
		enemy.RepathRemaining -= delta;
		if (enemy.RepathRemaining <= 0 && NavigationReady)
		{
			enemy.RepathRemaining = 0.25;
			if (NearestCell(from) is Vector2I start && NearestCell(to) is Vector2I end)
			{
				enemy.Waypoints.Clear();
				enemy.Waypoints.AddRange(_navigation.GetPointPath(start, end, true));
			}
		}
		for (int i = enemy.Waypoints.Count - 1; i >= 0; i--)
		{
			var waypoint = enemy.Waypoints[i];
			if (from.DistanceSquaredTo(waypoint) < 4) enemy.Waypoints.RemoveAt(i);
			else if (SegmentClear(from, waypoint, radius)) return from.DirectionTo(waypoint);
		}
		return Vector2.Zero;
	}

	private void OnEnemyDied(Enemy enemy)
	{
		_living.Remove(enemy);
		_pendingDeaths.Enqueue((enemy.GlobalPosition, enemy.Config));
		if (_resolvingDeaths) return;
		_resolvingDeaths = true;
		Callable.From(ResolveDeaths).CallDeferred();
	}

	private void ResolveDeaths()
	{
		var parent = GetParent<Node2D>();
		while (_pendingDeaths.TryDequeue(out var death))
		{
			if (Rng.Randf() < death.Config.DropChance)
			{
				var pickup = _pickupScene.Instantiate<Pickup>();
				pickup.Config = death.Config.ChoosePickup(Rng.Randf());
				pickup.Position = parent.ToLocal(death.Position);
				parent.AddChild(pickup);
			}
			if (death.Config.Explodes)
			{
				var explosion = _explosionScene.Instantiate<Explosion>();
				explosion.Position = parent.ToLocal(death.Position);
				parent.AddChild(explosion);
				explosion.Detonate();
			}
		}
		_resolvingDeaths = false;
	}
}
