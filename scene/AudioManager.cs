using System.Collections.Generic;
using Godot;

namespace WTField;

public partial class AudioManager : Node
{
	[Signal] public delegate void VolumeChangedEventHandler();
	[Signal] public delegate void SettingsSaveStateChangedEventHandler(bool failed);

	private const float DefaultMusicVolume = 0.6f;
	private const float DefaultSfxVolume = 0.8f;

	[Export] public string SettingsPath { get; set; } = "user://audio_settings.cfg";
	public bool SettingsSaveFailed { get; private set; }
	public float MusicVolume { get; private set; } = DefaultMusicVolume;
	public float SfxVolume { get; private set; } = DefaultSfxVolume;

	private AudioStream _winSound;
	private AudioStream _lossSound;
	private AudioStreamPlayer _music;
	private AudioStreamPlayer _result;
	private AudioStreamPlayer _preview;
	private Timer _saveTimer;
	private readonly Dictionary<string, (AudioStreamPlayer Player, ulong Cooldown)> _cues = new();
	private readonly Dictionary<string, ulong> _lastPlayMs = new();
	private bool _roundActive;
	private bool _gameplayPaused;
	private bool _settingsDirty;

	public override void _Ready()
	{
		_music = GetNode<AudioStreamPlayer>("Music");
		_result = GetNode<AudioStreamPlayer>("Result");
		_preview = GetNode<AudioStreamPlayer>("Preview");
		_saveTimer = GetNode<Timer>("SaveTimer");
		_cues["shot"] = (GetNode<AudioStreamPlayer>("Shot"), 60);
		_cues["footstep"] = (GetNode<AudioStreamPlayer>("Footstep"), 180);
		_cues["enemy_death"] = (GetNode<AudioStreamPlayer>("EnemyDeath"), 50);
		_cues["explosion"] = (GetNode<AudioStreamPlayer>("Explosion"), 80);
		_cues["pickup"] = (GetNode<AudioStreamPlayer>("Pickup"), 0);
		_cues["player_hurt"] = (GetNode<AudioStreamPlayer>("PlayerHurt"), 0);
		_winSound = GD.Load<AudioStream>("res://resources/audio/Cowboy_Secret.wav");
		_lossSound = GD.Load<AudioStream>("res://resources/audio/cowboy_dead.wav");
		var loopedMusic = (AudioStreamMP3)_music.Stream.Duplicate();
		loopedMusic.Loop = true;
		_music.Stream = loopedMusic;
		_saveTimer.Timeout += () => FlushSettings();
		LoadSettings();
	}

	public void StartRound()
	{
		StopRound();
		_roundActive = true;
		_music.Play();
	}

	public void FinishRound(bool won)
	{
		if (!_roundActive)
			return;

		_roundActive = false;
		_gameplayPaused = true;
		StopCombat();
		_music.Stop();
		_preview.Stop();
		_result.Stop();
		_lastPlayMs.Clear();
		_result.Stream = won ? _winSound : _lossSound;
		_result.Play();
	}

	public void StopRound()
	{
		_roundActive = false;
		_gameplayPaused = false;
		StopCombat();
		_music.Stop();
		_result.Stop();
		_preview.Stop();
		_lastPlayMs.Clear();
	}

	public void SetGameplayPaused(bool value)
	{
		_gameplayPaused = value;
		if (value)
			StopCombat();
	}

	public bool PlaySfx(string cue)
	{
		if (!_roundActive || _gameplayPaused || !_cues.TryGetValue(cue, out var entry))
			return false;
		var now = Time.GetTicksMsec();
		if (_lastPlayMs.TryGetValue(cue, out var last) && now - last < entry.Cooldown)
			return false;
		_lastPlayMs[cue] = now;
		entry.Player.Play();
		return true;
	}

	public void PreviewSfx() => _preview.Play();

	private void StopCombat()
	{
		foreach (var entry in _cues.Values)
			entry.Player.Stop();
	}

	public void SetMusicVolume(float value)
	{
		if (!float.IsFinite(value))
			return;
		value = Mathf.Clamp(value, 0f, 1f);
		if (Mathf.IsEqualApprox(value, MusicVolume))
			return;
		MusicVolume = value;
		VolumeUpdated();
	}

	public void SetSfxVolume(float value)
	{
		if (!float.IsFinite(value))
			return;
		value = Mathf.Clamp(value, 0f, 1f);
		if (Mathf.IsEqualApprox(value, SfxVolume))
			return;
		SfxVolume = value;
		VolumeUpdated();
	}

	private void VolumeUpdated()
	{
		ApplyVolumes();
		_settingsDirty = true;
		_saveTimer.Start();
		EmitSignal(SignalName.VolumeChanged);
	}

	private void ApplyVolumes()
	{
		ApplyBusVolume("Music", MusicVolume);
		ApplyBusVolume("SFX", SfxVolume);
	}

	private static void ApplyBusVolume(string bus, float volume)
	{
		var index = AudioServer.GetBusIndex(bus);
		if (index < 0)
			return;
		AudioServer.SetBusMute(index, volume == 0f);
		AudioServer.SetBusVolumeLinear(index, Mathf.Max(volume, 0.0001f));
	}

	public void LoadSettings()
	{
		_saveTimer.Stop();
		_settingsDirty = false;
		using var config = new ConfigFile();
		if (config.Load(SettingsPath) != Error.Ok)
			config.Clear();
		MusicVolume = ReadVolume(config, "music_volume", DefaultMusicVolume);
		SfxVolume = ReadVolume(config, "sfx_volume", DefaultSfxVolume);
		ApplyVolumes();
		SetSaveFailed(false);
		EmitSignal(SignalName.VolumeChanged);
	}

	private static float ReadVolume(ConfigFile config, string key, float fallback)
	{
		var value = config.GetValue("audio", key, fallback);
		if (value.VariantType is Variant.Type.Float or Variant.Type.Int && double.IsFinite(value.AsDouble()))
			return (float)Mathf.Clamp(value.AsDouble(), 0.0, 1.0);
		return fallback;
	}

	public Error FlushSettings()
	{
		_saveTimer.Stop();
		if (!_settingsDirty)
			return Error.Ok;
		using var config = new ConfigFile();
		config.SetValue("audio", "music_volume", MusicVolume);
		config.SetValue("audio", "sfx_volume", SfxVolume);
		var error = config.Save(SettingsPath);
		_settingsDirty = error != Error.Ok;
		SetSaveFailed(_settingsDirty);
		return error;
	}

	private void SetSaveFailed(bool failed)
	{
		SettingsSaveFailed = failed;
		EmitSignal(SignalName.SettingsSaveStateChanged, failed);
	}

	public override void _Notification(int what)
	{
		if (what == NotificationWMCloseRequest && _saveTimer != null)
			FlushSettings();
	}

	public override void _ExitTree() => FlushSettings();
}
