using System;
using System.Threading.Tasks;
using Godot;

namespace WTField;

public partial class AudioTests : Node
{
	private int _checks;
	private int _failures;
	private AudioManager _audio;
	private Node2D _world;
	private string _settingsFile;

	public override void _Ready()
	{
		Callable.From(Run).CallDeferred();
	}

	private async void Run()
	{
		try
		{
			_audio = GetTree().Root.GetNodeOrNull<AudioManager>("AudioManager");
			Check(_audio != null, "project provides the AudioManager autoload");
			if (_audio != null)
			{
				_settingsFile = $"res://.godot/audio_test_{OS.GetProcessId()}.cfg";
				_audio.SettingsPath = _settingsFile;
				_audio.LoadSettings();
				await Playback();
				await Settings();
				await GameplayEvents();
				await Footsteps();
				await SettingsPanelAndRestart();
			}
		}
		catch (Exception error)
		{
			_failures++;
			GD.PrintErr(error);
		}
		finally
		{
			if (_audio != null)
			{
				_audio.StopRound();
				_audio.FlushSettings();
				if (Godot.FileAccess.FileExists(_settingsFile))
					DirAccess.RemoveAbsolute(_settingsFile);
			}
			GD.Print($"Audio system: {_checks} checks, {_failures} failures");
			GetTree().Quit(_failures == 0 ? 0 : 1);
		}
	}

	private AudioStreamPlayer Channel(string name) => _audio.GetNode<AudioStreamPlayer>(name);
	private static bool Approx(double actual, double expected) => Mathf.IsEqualApprox((float)actual, (float)expected);
	private static T Scene<T>(string name) where T : Node2D => GD.Load<PackedScene>($"res://scene/{name}.tscn").Instantiate<T>();
	private SignalAwaiter Frame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

	private async Task WaitSeconds(double seconds)
	{
		// Audio throttling uses wall-clock time, including when gameplay is paused.
		var deadline = Time.GetTicksMsec() + (ulong)(seconds * 1000);
		while (Time.GetTicksMsec() < deadline)
			await Frame();
	}

	private async Task ClearWorld()
	{
		GetTree().Paused = false;
		_world.QueueFree();
		await Frame();
		await Frame();
		GetTree().CurrentScene = null;
		_audio.StopRound();
	}

	private void Check(bool condition, string description)
	{
		_checks++;
		if (!condition)
		{
			_failures++;
			GD.PrintErr($"FAIL: {description}");
		}
	}

	private async Task Playback()
	{
		var music = Channel("Music");
		var shot = Channel("Shot");
		var result = Channel("Result");
		Check(!_audio.PlaySfx("shot"), "combat audio rejected before round starts");
		_audio.StartRound();
		Check(music.Playing && ((AudioStreamMP3)music.Stream).Loop, "round starts looped Overworld music");
		Check(!_audio.PlaySfx("unknown"), "unknown cue safely rejected");
		Check(_audio.PlaySfx("shot") && shot.Playing, "successful gunshot starts actual playback");
		Check(!_audio.PlaySfx("shot"), "same-frame gunshot is throttled");
		await WaitSeconds(0.075);
		Check(_audio.PlaySfx("shot"), "gunshot allowed after 60ms cooldown");
		Check(shot.MaxPolyphony == 2, "rapid fire playback has a two-voice bound");
		Check(Channel("EnemyDeath").MaxPolyphony == 3, "enemy deaths have a three-voice bound");
		Check(Channel("Explosion").MaxPolyphony == 2, "chain explosions have a two-voice bound");
		_audio.SetGameplayPaused(true);
		GetTree().Paused = true;
		Check(!shot.Playing && music.Playing, "settings pause stops combat but preserves music");
		Check(!_audio.PlaySfx("pickup"), "paused gameplay cannot produce sound");
		_audio.PreviewSfx();
		Check(Channel("Preview").Playing, "preview works independently of gameplay pause");
		_audio.SetGameplayPaused(false);
		GetTree().Paused = false;
		_audio.FinishRound(false);
		GetTree().Paused = true;
		Check(!music.Playing && result.Playing, "defeat stops music and starts result while paused");
		Check(result.Stream.ResourcePath.EndsWith("cowboy_dead.wav"), "defeat uses death cue");
		await WaitSeconds(0.1);
		Check(result.Playing && !result.StreamPaused, "result continues through tree pause");
		_audio.FinishRound(true);
		Check(result.Stream.ResourcePath.EndsWith("cowboy_dead.wav"), "duplicate result cannot replace first outcome");
		Check(!_audio.PlaySfx("explosion"), "late chain explosions cannot play after result");
		GetTree().Paused = false;
		_audio.StartRound();
		Check(music.Playing && !result.Playing && !Channel("Preview").Playing, "restart clears old result and preview");
		Check(music.GetPlaybackPosition() < 0.1 && _audio.PlaySfx("shot"), "restart resets music and cooldown");
		_audio.FinishRound(true);
		Check(result.Stream.ResourcePath.EndsWith("Cowboy_Secret.wav"), "victory uses secret cue");
		_audio.StopRound();
		Check(!music.Playing && !result.Playing, "leaving round stops all audio");
	}

	private async Task Settings()
	{
		var musicBus = AudioServer.GetBusIndex("Music");
		var sfxBus = AudioServer.GetBusIndex("SFX");
		Check(musicBus > 0 && sfxBus > 0, "separate music and SFX buses exist");
		Check(Approx(_audio.MusicVolume, 0.6) && Approx(_audio.SfxVolume, 0.8), "missing settings use 60/80 defaults");
		_audio.SetMusicVolume(0.25f);
		_audio.SetSfxVolume(0.0f);
		Check(Approx(AudioServer.GetBusVolumeLinear(musicBus), 0.25), "music volume immediately reaches its bus");
		Check(AudioServer.IsBusMute(sfxBus) && !AudioServer.IsBusMute(musicBus), "zero SFX mutes only SFX");
		GetTree().Paused = true;
		await WaitSeconds(0.4);
		var saved = new ConfigFile();
		Check(saved.Load(_settingsFile) == Error.Ok, "debounced settings save runs while paused");
		Check(Approx(saved.GetValue("audio", "music_volume", -1.0).AsDouble(), 0.25), "saved music volume is correct");
		GetTree().Paused = false;
		_audio.LoadSettings();
		Check(Mathf.IsZeroApprox(_audio.SfxVolume) && Approx(_audio.MusicVolume, 0.25), "settings round trip retains independent volumes");
		_audio.SetSfxVolume(0.5f);
		Check(!AudioServer.IsBusMute(sfxBus), "raising volume unmutes SFX");
		_audio.StartRound();
		Check(Approx(_audio.MusicVolume, 0.25), "new round preserves volume");
		_audio.StopRound();
		saved.SetValue("audio", "music_volume", "bad value");
		saved.SetValue("audio", "sfx_volume", 2.0);
		saved.Save(_settingsFile);
		_audio.LoadSettings();
		Check(Approx(_audio.MusicVolume, 0.6) && Approx(_audio.SfxVolume, 1.0), "invalid field defaults while finite numeric field clamps");
		using var file = Godot.FileAccess.Open(_settingsFile, Godot.FileAccess.ModeFlags.Write);
		file.StoreString("[broken");
		file.Close();
		_audio.LoadSettings();
		Check(Approx(_audio.MusicVolume, 0.6) && Approx(_audio.SfxVolume, 0.8), "corrupt settings restore defaults");
		_audio.SetMusicVolume(float.NaN);
		_audio.SetSfxVolume(float.PositiveInfinity);
		Check(Approx(_audio.MusicVolume, 0.6) && Approx(_audio.SfxVolume, 0.8), "non-finite volume inputs cannot poison audio bus");
		_audio.SettingsPath = $"res://.godot/audio_missing_{OS.GetProcessId()}/settings.cfg";
		_audio.SetMusicVolume(0.3f);
		Check(_audio.FlushSettings() != Error.Ok && _audio.SettingsSaveFailed, "failed save is reported without losing live volume");
		Check(Approx(_audio.MusicVolume, 0.3), "save failure preserves current listening volume");
		_audio.SettingsPath = _settingsFile;
		Check(_audio.FlushSettings() == Error.Ok && !_audio.SettingsSaveFailed, "retry can recover settings save");
	}

	private async Task GameplayEvents()
	{
		_world = new Node2D();
		GetTree().Root.AddChild(_world);
		GetTree().CurrentScene = _world;
		_audio.StartRound();
		var player = Scene<Player>("player");
		_world.AddChild(player);
		player.SetPhysicsProcess(false);
		var shot = Channel("Shot");
		Check(!player.FireBullets(Vector2.Zero) && !shot.Playing, "rejected shot is silent");
		player.FireBullets(Vector2.Right);
		Check(shot.Playing, "actual normal shot produces gunshot");
		_audio.StartRound();
		player.ApplyPickup(GD.Load<PickupConfig>("res://resources/config/pickup_spiral.tres"));
		player.FireBullets(Vector2.Zero);
		Check(shot.Playing, "automatic spiral shot produces gunshot");
		player.TakeDamage(1);
		var hurt = Channel("PlayerHurt");
		Check(hurt.Playing, "nonlethal player damage produces hurt audio");
		hurt.Stop();
		player.TakeDamage(1);
		Check(!hurt.Playing, "invulnerable player rejects repeat hurt sound");
		var enemy = Scene<CharacterBody2D>("enemy");
		enemy.Set("config", GD.Load<Resource>("res://resources/config/enemy_armored.tres"));
		enemy.Position = new Vector2(200, 200);
		_world.AddChild(enemy);
		enemy.SetPhysicsProcess(false);
		enemy.Call("take_damage", 1);
		var death = Channel("EnemyDeath");
		Check(!death.Playing && !hurt.Playing, "enemy nonlethal damage remains silent");
		enemy.Call("take_damage", 100);
		Check(death.Playing, "enemy lethal damage plays death cue");
		death.Stop();
		await WaitSeconds(0.07);
		enemy.Call("take_damage", 100);
		Check(!death.Playing, "duplicate enemy death cannot replay sound after cooldown");
		var pickup = Scene<Pickup>("pickup");
		_world.AddChild(pickup);
		pickup.Position = new Vector2(300, 300);
		pickup.SetPhysicsProcess(false);
		pickup.OnBodyEntered(player);
		var powerup = Channel("Pickup");
		Check(!powerup.Playing, "invalid pickup is silent");
		pickup.Config = GD.Load<PickupConfig>("res://resources/config/pickup_spiral.tres");
		pickup.OnBodyEntered(player);
		Check(powerup.Playing, "successful refresh plays powerup");
		powerup.Stop();
		pickup.OnBodyEntered(player);
		Check(!powerup.Playing, "same pickup cannot sound twice");
		var freshPickup = Scene<Pickup>("pickup");
		freshPickup.Config = GD.Load<PickupConfig>("res://resources/config/pickup_speed.tres");
		freshPickup.Position = new Vector2(300, 300);
		_world.AddChild(freshPickup);
		freshPickup.OnBodyEntered(player);
		await Frame();
		await Frame();
		Check(!IsInstanceValid(freshPickup) && powerup.Playing, "pickup tail survives source deletion");
		var explosion = Scene<Node2D>("explosion");
		explosion.Position = new Vector2(500, 500);
		_world.AddChild(explosion);
		explosion.Call("detonate");
		var blast = Channel("Explosion");
		Check(blast.Playing, "detonation produces explosion sound");
		blast.Stop();
		await WaitSeconds(0.1);
		explosion.Call("detonate");
		Check(!blast.Playing, "repeat detonation stays silent after cooldown");
		var freshExplosion = Scene<Node2D>("explosion");
		freshExplosion.Position = new Vector2(500, 500);
		_world.AddChild(freshExplosion);
		freshExplosion.Call("detonate");
		await WaitSeconds(0.65);
		Check(!IsInstanceValid(freshExplosion) && blast.Playing, "explosion audio outlives its half-second animation");
		await ClearWorld();
	}

	private async Task Footsteps()
	{
		_world = new Node2D();
		GetTree().Root.AddChild(_world);
		GetTree().CurrentScene = _world;
		_audio.StartRound();
		var player = Scene<Player>("player");
		_world.AddChild(player);
		var foot = Channel("Footstep");
		Input.ActionPress("move_right");
		await WaitSeconds(0.35);
		Input.ActionRelease("move_right");
		Check(player.Position.X > 32.0 && foot.Playing, "real movement produces a distance-based footstep");
		await WaitSeconds(0.3);
		Check(!foot.Playing, "stationary player does not repeat footsteps");
		var wall = new StaticBody2D();
		var shape = new RectangleShape2D();
		shape.Size = new Vector2(20, 200);
		var collision = new CollisionShape2D();
		collision.Shape = shape;
		wall.AddChild(collision);
		wall.Position = player.Position + new Vector2(20, 0);
		_world.AddChild(wall);
		Input.ActionPress("move_right");
		await WaitSeconds(0.7);
		Check(!foot.Playing, "pressing into wall does not produce footsteps");
		Input.ActionRelease("move_right");
		await ClearWorld();
	}

	private async Task SettingsPanelAndRestart()
	{
		var game = Scene<Game>("game");
		_world = game;
		GetTree().Root.AddChild(_world);
		GetTree().CurrentScene = _world;
		var panel = game.GetNodeOrNull<AudioSettings>("HUD/AudioSettings");
		Check(panel != null, "main scene provides audio settings panel");
		Check(Channel("Music").Playing, "main scene starts music on entry");
		if (panel == null)
		{
			await ClearWorld();
			return;
		}
		var musicSlider = panel.MusicSlider;
		var sfxSlider = panel.SfxSlider;
		var closeButton = panel.CloseButton;
		var player = game.GetNode<Player>("Player");
		player.ApplyPickup(GD.Load<PickupConfig>("res://resources/config/pickup_speed.tres"));
		game.GetNode("EnemyDirector").Call("advance_spawning", 1.9);
		panel.GetNode("SoundButton").EmitSignal(BaseButton.SignalName.Pressed);
		Check(panel.IsOpen() && GetTree().Paused, "sound button opens modal and pauses gameplay");
		var timeBefore = game.RemainingTime;
		var buffBefore = player.BuffController.GetRemainingTime(PickupKind.Speed);
		var positionBefore = player.Position;
		var enemiesBefore = game.GetNode("EnemyDirector").Call("get_alive_count").AsInt32();
		Input.ActionPress("move_right");
		Input.ActionPress("shoot_right");
		await WaitSeconds(0.4);
		Input.ActionRelease("move_right");
		Input.ActionRelease("shoot_right");
		Check(Approx(game.RemainingTime, timeBefore), "settings freezes countdown");
		Check(Approx(player.BuffController.GetRemainingTime(PickupKind.Speed), buffBefore), "settings freezes buff duration");
		Check(player.Position == positionBefore && !Channel("Shot").Playing, "settings freezes movement and firing");
		Check(game.GetNode("EnemyDirector").Call("get_alive_count").AsInt32() == enemiesBefore, "settings freezes enemy spawning");
		Check(Channel("Music").Playing, "music continues while adjusting settings");
		Check(musicSlider.HasFocus(), "modal initially focuses music slider");
		Check(closeButton.FindNextValidFocus() == musicSlider, "Tab navigation stays inside modal");
		sfxSlider.Value = 35.0;
		await WaitSeconds(0.2);
		Check(Channel("Preview").Playing, "completed keyboard SFX adjustment previews sound");
		musicSlider.Value = 45.0;
		closeButton.EmitSignal(BaseButton.SignalName.Pressed);
		Check(!GetTree().Paused && !panel.IsOpen(), "close resumes active round");
		var saved = new ConfigFile();
		saved.Load(_settingsFile);
		Check(Approx(saved.GetValue("audio", "music_volume", -1.0).AsDouble(), 0.45), "closing panel flushes newest settings");
		var escape = new InputEventKey();
		escape.PhysicalKeycode = Key.Escape;
		escape.Pressed = true;
		Input.ParseInputEvent(escape);
		await Frame();
		Check(panel.IsOpen() && GetTree().Paused, "Escape opens settings via actual input routing");
		escape.Pressed = false;
		Input.ParseInputEvent(escape);
		panel.CloseSettings();
		GetTree().Paused = true;
		panel.OpenSettings();
		panel.CloseSettings();
		Check(GetTree().Paused, "closing settings preserves an existing pause");
		GetTree().Paused = false;
		panel.OpenSettings();
		game.EndGame(true);
		panel.CloseSettings();
		Check(GetTree().Paused && game.IsRoundOver, "closing over victory never unpauses completed round");
		Check(Channel("Result").Playing && !Channel("Music").Playing, "game victory plays result during pause");
		_world.GetNode("HUD/GameOver/Center/Panel/Content/Restart").EmitSignal(BaseButton.SignalName.Pressed);
		await Frame();
		await Frame();
		game = (Game)GetTree().CurrentScene;
		_world = game;
		Check(!GetTree().Paused && !game.IsRoundOver && Channel("Music").Playing, "restart creates active round with music");
		Check(!Channel("Result").Playing && Approx(_audio.SfxVolume, 0.35), "restart clears result but retains volume");
		player = game.GetNode<Player>("Player");
		player.TakeDamage(100);
		Check(GetTree().Paused && Channel("Result").Stream.ResourcePath.EndsWith("cowboy_dead.wav"), "actual player death uses one defeat cue");
		Check(!Channel("PlayerHurt").Playing, "fatal player damage does not layer hurt cue");
		await ClearWorld();
	}
}
